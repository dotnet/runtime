// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Net.Test.Common;
using System.Security.Authentication;
using System.Security.Authentication.ExtendedProtection;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using Microsoft.DotNet.XUnitExtensions;

using TestCertificates = System.Net.Test.Common.Configuration.Certificates;
using InvalidHelloKind = System.Net.Security.Tests.TlsFrameHelperTests.InvalidHelloKind;

namespace System.Net.Security.Tests
{
    [PlatformSpecific(TestPlatforms.Linux | TestPlatforms.FreeBSD | TestPlatforms.Windows | TestPlatforms.OSX)]
    public class TlsSessionTests
    {
        private const int CipherBufSize = 32 * 1024;

        private static TlsBufferSession NewBufferSession(TlsContext ctx)
        {
            TlsBufferSession session = new TlsBufferSession();
            session.SetContext(ctx);
            return session;
        }

        private static TlsSocketSession NewSocketSession(TlsContext ctx, SafeSocketHandle handle)
        {
            TlsSocketSession session = new TlsSocketSession(handle);
            session.SetContext(ctx);
            return session;
        }

        private static byte[] GetClientHelloBytesHelper(TlsSession session)
        {
            int len = session.GetClientHelloLength();
            if (len == 0)
            {
                throw new InvalidOperationException("ClientHello bytes are not available.");
            }
            byte[] buf = new byte[len];
            bool ok = session.TryGetClientHelloBytes(buf, out int written);
            Assert.True(ok);
            Assert.Equal(len, written);
            return buf;
        }

        [Fact]
        public async Task ServerSession_AgainstSslStreamClient_HandshakeAndPingPong_Succeeds()
        {
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
            using (clientStream)
            using (serverStream)
            using (SslStream clientSsl = new SslStream(clientStream, leaveInnerStreamOpen: false, TestHelper.AllowAnyServerCertificate))
            {
                using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions
                {
                    ServerCertificate = serverCert,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    ClientCertificateRequired = false,
                });
                using TlsBufferSession session = NewBufferSession(ctx);

                Task clientHandshake = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = serverName,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
                });

                Task serverHandshake = DriveHandshakeAsync(session, serverStream);

                await Task.WhenAll(clientHandshake, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));

                Assert.True(session.IsHandshakeComplete);
                Assert.True(clientSsl.IsAuthenticated);
                Assert.True(session.NegotiatedProtocol is SslProtocols.Tls12 or SslProtocols.Tls13);

                // Steady-state ping-pong.
                byte[] ping = "PING"u8.ToArray();
                byte[] pong = "PONG"u8.ToArray();

                // Client → server
                Task clientWrite = clientSsl.WriteAsync(ping).AsTask();
                byte[] received = await ReadOnePlaintextRecordAsync(session, serverStream, expectedLength: ping.Length);
                await clientWrite;
                Assert.Equal(ping, received);

                // Server → client
                await WritePlaintextAsync(session, serverStream, pong);
                byte[] back = new byte[pong.Length];
                int n = 0;
                while (n < back.Length)
                {
                    int r = await clientSsl.ReadAsync(back.AsMemory(n));
                    Assert.True(r > 0, "Client read returned 0 unexpectedly.");
                    n += r;
                }
                Assert.Equal(pong, back);
            }
        }

        // Server starts with TlsContext.CreateServer(new SslServerAuthenticationOptions()) - no options
        // baked in. ProcessHandshake parses the ClientHello, surfaces NeedsServerOptions with
        // ClientHelloInfo populated, and the caller picks options based on SNI before resuming.
        [Fact]
        public async Task ServerSession_DeferredOptions_SelectedFromSni_Succeeds()
        {
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            int factoryCalls = 0;
            string? observedSni = null;

            (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
            using (clientStream)
            using (serverStream)
            using (SslStream clientSsl = new SslStream(clientStream, leaveInnerStreamOpen: false, TestHelper.AllowAnyServerCertificate))
            {
                using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions());
                using TlsBufferSession session = NewBufferSession(ctx);

                Task clientHandshake = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = serverName,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
                });

                using TlsContext hostCtx = TlsContext.CreateServer(new SslServerAuthenticationOptions
                {
                    ServerCertificate = serverCert,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                });
                Task serverHandshake = DriveHandshakeAsync(session, serverStream, hello =>
                {
                    factoryCalls++;
                    observedSni = hello.ServerName;
                    return hostCtx;
                });

                await Task.WhenAll(clientHandshake, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));

                Assert.True(session.IsHandshakeComplete);
                Assert.True(clientSsl.IsAuthenticated);
                Assert.Equal(1, factoryCalls);
                Assert.Equal(serverName, observedSni);
            }
        }

        // Two consecutive handshakes against the same TlsContext / SslStream client
        // pair. With AllowTlsResume=true (default), the second handshake should resume
        // and transfer significantly fewer bytes than the first (no Certificate
        // message, abbreviated key exchange). With AllowTlsResume=false the byte
        // counts must be similar.
        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsNotWindows))]
        [InlineData(SslProtocols.Tls12, true)]
        [InlineData(SslProtocols.Tls12, false)]
        [InlineData(SslProtocols.Tls13, true)]
        [InlineData(SslProtocols.Tls13, false)]
        public async Task ServerSession_TlsResume_HonorsAllowTlsResumeOption(SslProtocols protocol, bool allowResume)
        {
            if (OperatingSystem.IsMacOS())
            {
                // Legacy SecureTransport server-side session cache / ticket issuance is not wired up,
                // so resumption never measurably shrinks the second handshake.
                throw new SkipTestException("Legacy SecureTransport server-side session cache / ticket issuance is not wired up on macOS.");
            }

            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();

            // Use a unique SNI name, as SslStreamTlsResumeTests does. The client-side session cache
            // lives on a process-wide SSL_CTX shared by every client with the same protocols and
            // client certificate, and holds a single session per SNI name. With the certificate
            // name, a test running concurrently in this assembly can overwrite our cached ticket
            // with one issued by its own server, which this server then cannot decrypt.
            string targetHost = Guid.NewGuid().ToString("N");

            using TlsContext serverCtx = TlsContext.CreateServer(new SslServerAuthenticationOptions
            {
                ServerCertificate = serverCert,
                EnabledSslProtocols = protocol,
                ClientCertificateRequired = false,
                AllowTlsResume = allowResume,
            });

            long bytes1 = await MeasureHandshakeBytesAsync(serverCtx, targetHost, protocol);
            long bytes2 = await MeasureHandshakeBytesAsync(serverCtx, targetHost, protocol);

            if (allowResume)
            {
                // Resumption omits the server Certificate (~1KB+ for the test cert)
                // and CertVerify. TLS 1.3 saves ~25-40% with small test certs; TLS 1.2
                // saves more (full key-exchange also skipped). Use 25% as the floor so
                // the test doesn't flake when the exact wire savings drift with
                // OpenSSL / session-ticket size / cert size across environments.
                Assert.True(bytes2 < bytes1 * 0.75,
                    $"Expected resumed handshake to be smaller. first={bytes1} second={bytes2}");
            }
            else
            {
                // No resume: byte counts must be within ~25% of each other.
                long diff = Math.Abs(bytes2 - bytes1);
                Assert.True(diff < bytes1 / 4,
                    $"Expected similar handshake sizes when resume disabled. first={bytes1} second={bytes2}");
            }
        }

        private static async Task<long> MeasureHandshakeBytesAsync(TlsContext serverCtx, string targetHost, SslProtocols protocol)
        {
            (Socket cs, Socket ss) = await CreateLoopbackSocketPairAsync();
            using (cs)
            using (ss)
            {
                var counter = new ByteCountingStream(new NetworkStream(ss, ownsSocket: false));
                using var clientStream = new NetworkStream(cs, ownsSocket: false);
                using var clientSsl = new SslStream(clientStream, leaveInnerStreamOpen: false, TestHelper.AllowAnyServerCertificate);
                using TlsBufferSession session = NewBufferSession(serverCtx);

                Task clientHandshake = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = targetHost,
                    EnabledSslProtocols = protocol,
                    RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
                });
                Task serverHandshake = DriveHandshakeAsync(session, counter);
                await Task.WhenAll(clientHandshake, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));

                // Round-trip a byte so any TLS 1.3 NewSessionTicket records are flushed
                // and counted before the connection tears down.
                await clientSsl.WriteAsync(new byte[] { 0xAB });
                byte[] received = await ReadOnePlaintextRecordAsync(session, counter, expectedLength: 1);
                Assert.Equal(0xAB, received[0]);
                await WritePlaintextAsync(session, counter, new byte[] { 0xCD });
                byte[] rx = new byte[1];
                int n = await clientSsl.ReadAsync(rx);
                Assert.Equal(1, n);
                Assert.Equal(0xCD, rx[0]);

                return counter.BytesRead + counter.BytesWritten;
            }
        }

        private sealed class ByteCountingStream : Stream
        {
            private readonly Stream _inner;
            public long BytesRead;
            public long BytesWritten;
            public ByteCountingStream(Stream inner) { _inner = inner; }
            public override bool CanRead => _inner.CanRead;
            public override bool CanWrite => _inner.CanWrite;
            public override bool CanSeek => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() => _inner.Flush();
            public override Task FlushAsync(CancellationToken ct) => _inner.FlushAsync(ct);
            public override long Seek(long o, SeekOrigin r) => throw new NotSupportedException();
            public override void SetLength(long v) => throw new NotSupportedException();
            public override int Read(byte[] b, int o, int c) { int n = _inner.Read(b, o, c); BytesRead += n; return n; }
            public override async ValueTask<int> ReadAsync(Memory<byte> m, CancellationToken ct = default) { int n = await _inner.ReadAsync(m, ct); BytesRead += n; return n; }
            public override void Write(byte[] b, int o, int c) { _inner.Write(b, o, c); BytesWritten += c; }
            public override async ValueTask WriteAsync(ReadOnlyMemory<byte> m, CancellationToken ct = default) { await _inner.WriteAsync(m, ct); BytesWritten += m.Length; }
        }

        [Fact]
        public void TlsContext_EmptyServerOptions_DefersResolution()
        {
            // An empty server options bag (no certificate, no selection callback) is allowed:
            // the server-side session parses the ClientHello and suspends on NeedsTlsContext so
            // the caller can resolve options via SetContext (e.g. SNI-driven).
            using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions());

            Assert.Throws<ArgumentNullException>(() => TlsContext.CreateServer((SslServerAuthenticationOptions)null!));
            Assert.Throws<ArgumentNullException>(() => TlsContext.CreateClient((SslClientAuthenticationOptions)null!));
        }

        [Fact]
        public void TlsSession_OperationsBeforeHandshake_Throw()
        {
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions { ServerCertificate = serverCert });
            using TlsBufferSession session = NewBufferSession(ctx);

            byte[] buf = new byte[16];
            Assert.Throws<InvalidOperationException>(() => session.Write(buf, buf, out _, out _));
            Assert.Throws<InvalidOperationException>(() => session.Read(buf, buf, out _, out _));
        }

        // RequestClientCertificate drives the post-handshake CertificateRequest and is a
        // server-only operation. Calling it on a client session must throw
        // InvalidOperationException. The server-only guard is checked before both the
        // handshake-complete guard and the Apple PlatformNotSupportedException path, so the
        // throw is observable without any handshake and is consistent across every platform.
        [Fact]
        public void ClientSession_RequestClientCertificate_ThrowsInvalidOperation()
        {
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            using TlsContext ctx = TlsContext.CreateClient(new SslClientAuthenticationOptions
            {
                TargetHost = serverName,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
            });
            using TlsBufferSession session = NewBufferSession(ctx);

            byte[] scratch = new byte[CipherBufSize];
            Assert.Throws<InvalidOperationException>(() => session.RequestClientCertificate(scratch, out _));
        }

        // The TargetHostName setter overrides the current value on both roles and clears it when
        // set to null. On a client this backs SNI / hostname validation; on a server it backs the
        // SNI value surfaced to the caller. Only the getter was previously exercised.
        [Fact]
        public void TargetHostName_Setter_OverridesAndClearsValue()
        {
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            using TlsContext serverCtx = TlsContext.CreateServer(new SslServerAuthenticationOptions
            {
                ServerCertificate = serverCert,
            });
            using TlsBufferSession serverSession = NewBufferSession(serverCtx);

            // Server: no ClientHello processed yet, so the getter starts null.
            Assert.Null(serverSession.TargetHostName);
            serverSession.TargetHostName = "server.example.com";
            Assert.Equal("server.example.com", serverSession.TargetHostName);
            serverSession.TargetHostName = null;
            Assert.Null(serverSession.TargetHostName);

            using TlsContext clientCtx = TlsContext.CreateClient(new SslClientAuthenticationOptions
            {
                TargetHost = "initial.example.com",
                RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
            });
            using TlsBufferSession clientSession = NewBufferSession(clientCtx);

            // Client: the getter reflects the supplied TargetHost, then the override, then clears.
            Assert.Equal("initial.example.com", clientSession.TargetHostName);
            clientSession.TargetHostName = "override.example.com";
            Assert.Equal("override.example.com", clientSession.TargetHostName);
            clientSession.TargetHostName = null;
            Assert.Null(clientSession.TargetHostName);
        }

        [Fact]
        public async Task ServerSession_Shutdown_DeliversCloseNotifyToSslStreamClient()
        {
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
            using (clientStream)
            using (serverStream)
            using (SslStream clientSsl = new SslStream(clientStream, leaveInnerStreamOpen: false, TestHelper.AllowAnyServerCertificate))
            {
                using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions
                {
                    ServerCertificate = serverCert,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    ClientCertificateRequired = false,
                });
                using TlsBufferSession session = NewBufferSession(ctx);

                Task clientHandshake = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = serverName,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
                });
                Task serverHandshake = DriveHandshakeAsync(session, serverStream);
                await Task.WhenAll(clientHandshake, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));

                byte[] scratch = ArrayPool<byte>.Shared.Rent(CipherBufSize);
                try
                {
                    TlsOperationStatus status;
                    do
                    {
                        status = session.Shutdown(scratch, out int produced);
                        if (produced > 0)
                        {
                            await serverStream.WriteAsync(scratch.AsMemory(0, produced));
                            await serverStream.FlushAsync();
                        }
                    }
                    while (status == TlsOperationStatus.DestinationTooSmall);

                    Assert.Equal(TlsOperationStatus.Closed, status);
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(scratch);
                }

                // Client should observe EOF (close_notify) on the next read.
                byte[] buf = new byte[16];
                int n = await clientSsl.ReadAsync(buf).AsTask().WaitAsync(TimeSpan.FromSeconds(30));
                Assert.Equal(0, n);
            }
        }

        [Fact]
        public async Task ServerSession_MutualAuth_InitialHandshake_InvokesValidator()
        {
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            using X509Certificate2 clientCert = TestCertificates.GetClientCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            int validatorCalls = 0;
            X509Certificate2? observedClientCert = null;

            (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
            using (clientStream)
            using (serverStream)
            using (SslStream clientSsl = new SslStream(clientStream, leaveInnerStreamOpen: false, TestHelper.AllowAnyServerCertificate))
            {
                using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions
                {
                    ServerCertificate = serverCert,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    ClientCertificateRequired = true,
                    RemoteCertificateValidationCallback = (s, c, ch, e) =>
                    {
                        validatorCalls++;
                        observedClientCert = c as X509Certificate2;
                        return true;
                    },
                });
                using TlsBufferSession session = NewBufferSession(ctx);

                Task clientHandshake = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = serverName,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    ClientCertificates = new X509CertificateCollection { clientCert },
                    RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
                });
                Task serverHandshake = DriveHandshakeAsync(session, serverStream);
                await Task.WhenAll(clientHandshake, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));

                Assert.True(session.IsHandshakeComplete);
                Assert.Equal(1, validatorCalls);
                Assert.NotNull(observedClientCert);
                Assert.Equal(clientCert.Thumbprint, observedClientCert!.Thumbprint);

                using X509Certificate2? remote = session.GetRemoteCertificate();
                Assert.NotNull(remote);
                Assert.Equal(clientCert.Thumbprint, remote!.Thumbprint);
            }
        }

        [Fact]
        public async Task ServerSession_ExternalValidation_PreservesClientCertificateChain()
        {
            const string serverName = "localhost";
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            using X509Certificate2 preexistingExtraCertificate = TestCertificates.GetClientCertificate();
            using TestCertificates.PkiHolder clientPki = TestCertificates.GenerateCertificates(
                serverName,
                serverCertificate: false);
            X509Certificate2 expectedIntermediate = clientPki.IssuerChain[0];

            X509ChainPolicy chainPolicy = new X509ChainPolicy
            {
                RevocationMode = X509RevocationMode.NoCheck,
            };
            chainPolicy.ExtraStore.Add(preexistingExtraCertificate);

            int validatorCalls = 0;
            bool callbackSawPreexistingCertificate = false;
            bool callbackSawPeerIntermediate = false;
            bool sessionSawPeerIntermediate = false;
            bool sessionSawPeerLeaf = false;
            bool sessionSawPreexistingCertificate = false;
            bool secondValidationSawFirstPeerIntermediate = false;
            using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions
            {
                ServerCertificate = serverCert,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                ClientCertificateRequired = true,
                CertificateChainPolicy = chainPolicy,
                RemoteCertificateValidationCallback = (_, _, chain, _) =>
                {
                    validatorCalls++;
                    Assert.NotNull(chain);
                    if (validatorCalls == 1)
                    {
                        callbackSawPreexistingCertificate = chain.ChainPolicy.ExtraStore.Find(
                            X509FindType.FindByThumbprint,
                            preexistingExtraCertificate.Thumbprint,
                            validOnly: false).Count > 0;
                        callbackSawPeerIntermediate = chain.ChainPolicy.ExtraStore.Find(
                            X509FindType.FindByThumbprint,
                            expectedIntermediate.Thumbprint,
                            validOnly: false).Count > 0;
                    }
                    else
                    {
                        secondValidationSawFirstPeerIntermediate = chain.ChainPolicy.ExtraStore.Find(
                            X509FindType.FindByThumbprint,
                            expectedIntermediate.Thumbprint,
                            validOnly: false).Count > 0;
                    }
                    return true;
                },
            });

            (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
            using (clientStream)
            using (serverStream)
            using (SslStream clientSsl = new SslStream(clientStream, leaveInnerStreamOpen: false, TestHelper.AllowAnyServerCertificate))
            {
                using TlsBufferSession session = NewBufferSession(ctx);

                Task clientHandshake = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = serverName,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    ClientCertificateContext = clientPki.CreateSslStreamCertificateContext(),
                    RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
                });

                Task serverHandshake = DriveHandshakeWithExternalValidationAsync(
                    session,
                    serverStream,
                    onSuspend: () =>
                    {
                        X509Certificate2Collection? remoteCertificates = session.GetRemoteCertificates();
                        if (remoteCertificates is not null)
                        {
                            sessionSawPeerIntermediate = remoteCertificates.Find(
                                X509FindType.FindByThumbprint,
                                expectedIntermediate.Thumbprint,
                                validOnly: false).Count > 0;
                            sessionSawPeerLeaf = remoteCertificates.Find(
                                X509FindType.FindByThumbprint,
                                clientPki.EndEntity.Thumbprint,
                                validOnly: false).Count > 0;
                            sessionSawPreexistingCertificate = remoteCertificates.Find(
                                X509FindType.FindByThumbprint,
                                preexistingExtraCertificate.Thumbprint,
                                validOnly: false).Count > 0;
                        }
                        session.AcceptWithDefaultValidation();
                    });

                await Task.WhenAll(clientHandshake, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));

                Assert.Equal(1, validatorCalls);
                Assert.True(callbackSawPreexistingCertificate);
                Assert.True(callbackSawPeerIntermediate);
                Assert.True(sessionSawPeerIntermediate);
                Assert.False(sessionSawPeerLeaf);
                Assert.False(sessionSawPreexistingCertificate);
                Assert.True(session.IsHandshakeComplete);
                Assert.True(clientSsl.IsAuthenticated);
            }

            (clientStream, serverStream) = TestHelper.GetConnectedStreams();
            using (clientStream)
            using (serverStream)
            using (SslStream clientSsl = new SslStream(clientStream, leaveInnerStreamOpen: false, TestHelper.AllowAnyServerCertificate))
            using (TlsBufferSession session = NewBufferSession(ctx))
            {
                Task clientHandshake = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = serverName,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    ClientCertificates = new X509CertificateCollection { preexistingExtraCertificate },
                    RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
                });
                Task serverHandshake = DriveHandshakeWithExternalValidationAsync(
                    session,
                    serverStream,
                    onSuspend: () => session.AcceptWithDefaultValidation());

                await Task.WhenAll(clientHandshake, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));

                Assert.Equal(2, validatorCalls);
                Assert.False(secondValidationSawFirstPeerIntermediate);
                Assert.True(session.IsHandshakeComplete);
                Assert.True(clientSsl.IsAuthenticated);
            }
        }

        [Fact]
        public async Task ServerSession_ExternalValidation_ConcurrentSessionsPreserveOwnCertificateChain()
        {
            const int SessionCount = 4;
            const string serverName = "localhost";
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions
            {
                ServerCertificate = serverCert,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                ClientCertificateRequired = true,
                CertificateChainPolicy = new X509ChainPolicy
                {
                    RevocationMode = X509RevocationMode.NoCheck,
                },
            });

            TestCertificates.PkiHolder?[] clientPkis = new TestCertificates.PkiHolder?[SessionCount];
            try
            {
                Task[] handshakes = new Task[SessionCount];
                for (int i = 0; i < SessionCount; i++)
                {
                    clientPkis[i] = TestCertificates.GenerateCertificates(
                        serverName,
                        testName: $"{nameof(ServerSession_ExternalValidation_ConcurrentSessionsPreserveOwnCertificateChain)}_{i}",
                        serverCertificate: false);
                }

                for (int i = 0; i < SessionCount; i++)
                {
                    handshakes[i] = RunHandshakeAsync(clientPkis[i]!);
                }

                await Task.WhenAll(handshakes).WaitAsync(TimeSpan.FromSeconds(30));
            }
            finally
            {
                foreach (TestCertificates.PkiHolder? clientPki in clientPkis)
                {
                    clientPki?.Dispose();
                }
            }

            async Task RunHandshakeAsync(TestCertificates.PkiHolder clientPki)
            {
                X509Certificate2 expectedIntermediate = clientPki.IssuerChain[0];
                (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
                using (clientStream)
                using (serverStream)
                using (SslStream clientSsl = new SslStream(clientStream, leaveInnerStreamOpen: false, TestHelper.AllowAnyServerCertificate))
                using (TlsBufferSession session = NewBufferSession(ctx))
                {
                    Task clientHandshake = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                    {
                        TargetHost = serverName,
                        EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                        ClientCertificateContext = clientPki.CreateSslStreamCertificateContext(),
                        RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
                    });
                    Task serverHandshake = DriveHandshakeWithExternalValidationAsync(
                        session,
                        serverStream,
                        onSuspend: () =>
                        {
                            X509Certificate2Collection? remoteCertificates = session.GetRemoteCertificates();
                            Assert.NotNull(remoteCertificates);
                            Assert.NotEmpty(remoteCertificates.Find(
                                X509FindType.FindByThumbprint,
                                expectedIntermediate.Thumbprint,
                                validOnly: false));
                            Assert.Empty(remoteCertificates.Find(
                                X509FindType.FindByThumbprint,
                                clientPki.EndEntity.Thumbprint,
                                validOnly: false));

                            for (int i = 0; i < clientPkis.Length; i++)
                            {
                                TestCertificates.PkiHolder? otherPki = clientPkis[i];
                                if (otherPki is not null && !ReferenceEquals(otherPki, clientPki))
                                {
                                    Assert.Empty(remoteCertificates.Find(
                                        X509FindType.FindByThumbprint,
                                        otherPki.IssuerChain[0].Thumbprint,
                                        validOnly: false));
                                }
                            }

                            session.SetRemoteCertificateValidationResult(SslPolicyErrors.None);
                        });

                    await Task.WhenAll(clientHandshake, serverHandshake);
                    Assert.True(session.IsHandshakeComplete);
                    Assert.True(clientSsl.IsAuthenticated);
                }
            }
        }

        [Fact]
        public async Task ServerSession_ExternalValidation_ConcurrentLeafOnlySessionsDoNotShareChainPolicy()
        {
            const int SessionCount = 4;
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            using X509Certificate2 clientCert = TestCertificates.GetClientCertificate();

            object callbackLock = new object();
            bool sharedPolicyObserved = false;
            int validatorCalls = 0;
            using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions
            {
                ServerCertificate = serverCert,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                ClientCertificateRequired = true,
                CertificateChainPolicy = new X509ChainPolicy
                {
                    RevocationMode = X509RevocationMode.NoCheck,
                },
                RemoteCertificateValidationCallback = (_, _, chain, _) =>
                {
                    Assert.NotNull(chain);
                    lock (callbackLock)
                    {
                        sharedPolicyObserved |= chain.ChainPolicy.CertificatePolicy.Count != 0;
                        chain.ChainPolicy.CertificatePolicy.Add(new System.Security.Cryptography.Oid("1.3.6.1.4.1.311.99999.1"));
                    }
                    Interlocked.Increment(ref validatorCalls);
                    return true;
                },
            });

            Task[] handshakes = new Task[SessionCount];
            for (int i = 0; i < SessionCount; i++)
            {
                handshakes[i] = RunHandshakeAsync();
            }

            await Task.WhenAll(handshakes).WaitAsync(TimeSpan.FromSeconds(30));

            Assert.Equal(SessionCount, validatorCalls);
            Assert.False(sharedPolicyObserved);

            async Task RunHandshakeAsync()
            {
                string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);
                (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
                using (clientStream)
                using (serverStream)
                using (SslStream clientSsl = new SslStream(clientStream, leaveInnerStreamOpen: false, TestHelper.AllowAnyServerCertificate))
                using (TlsBufferSession session = NewBufferSession(ctx))
                {
                    Task clientHandshake = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                    {
                        TargetHost = serverName,
                        EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                        ClientCertificates = new X509CertificateCollection { clientCert },
                        RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
                    });
                    Task serverHandshake = DriveHandshakeWithExternalValidationAsync(
                        session,
                        serverStream,
                        onSuspend: () =>
                        {
                            Assert.Null(session.GetRemoteCertificates());
                            session.AcceptWithDefaultValidation();
                        });

                    await Task.WhenAll(clientHandshake, serverHandshake);
                    Assert.True(session.IsHandshakeComplete);
                    Assert.True(clientSsl.IsAuthenticated);
                }
            }
        }

        // Cross-platform baseline: SslStream on BOTH sides, server rejects client cert.
        // - TLS 1.2 with OpenSSL: server validates client cert before sending ServerFinished, so the
        //   client's AuthenticateAsClientAsync must throw AuthenticationException.
        // - TLS 1.3 (all backends), and TLS 1.2 on Windows SChannel: server sends its Finished before
        //   the user RemoteCertificateValidationCallback runs, so the client's AuthenticateAsClientAsync
        //   completes; the rejection surfaces only on the first encrypted I/O after handshake
        //   (TLS 1.3 per RFC 8446 §4.4.2.4; SChannel because the user callback fires after ASC).
        // This pins the protocol-level expectation against which TlsSession behavior is compared.
        //
        // AllowTlsResume is disabled on both peers because the mid-handshake rejection contract only
        // holds for a full handshake. On an abbreviated (resumed) handshake there is no Certificate
        // exchange, and the server sends its Finished before the user RemoteCertificateValidationCallback
        // runs, so the client's AuthenticateAsClientAsync completes and the rejection surfaces post-hoc.
        // Without this, a session cached by a sibling parallel test lets this client resume and the
        // Tls12 row observes the post-hoc timing instead.
        [Theory]
        [InlineData(SslProtocols.Tls12)]
        [InlineData(SslProtocols.Tls13)]
        public async Task SslStreamServer_RejectsClientCert_ClientObservesAlert(SslProtocols protocol)
        {
            if (protocol == SslProtocols.Tls13 && !PlatformDetection.SupportsTls13)
            {
                // Skip TLS 1.3 rows on platforms where TLS 1.3 is unavailable (macOS SecureTransport,
                // Windows Server 2019 legacy SCHANNEL_CRED path, etc.).
                return;
            }

            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            using X509Certificate2 clientCert = TestCertificates.GetClientCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
            using (clientStream)
            using (serverStream)
            using (SslStream clientSsl = new SslStream(clientStream, leaveInnerStreamOpen: false, TestHelper.AllowAnyServerCertificate))
            using (SslStream serverSsl = new SslStream(serverStream, leaveInnerStreamOpen: false, (_, _, _, _) => false))
            {
                Task serverAuth = serverSsl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificate = serverCert,
                    EnabledSslProtocols = protocol,
                    AllowTlsResume = false,
                    ClientCertificateRequired = true,
                });
                Task clientAuth = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = serverName,
                    EnabledSslProtocols = protocol,
                    AllowTlsResume = false,
                    ClientCertificates = new X509CertificateCollection { clientCert },
                    RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
                });

                await Assert.ThrowsAsync<AuthenticationException>(() => serverAuth.WaitAsync(TimeSpan.FromSeconds(30)));

                // Only OpenSSL Tls12 rejects the handshake mid-flight (ServerFinished withheld);
                // TLS 1.3 and Windows SChannel Tls12 complete the client-side handshake and surface
                // the alert on the first encrypted I/O.
                bool inHandshake = protocol == SslProtocols.Tls12 && !OperatingSystem.IsWindows();
                if (inHandshake)
                {
                    await Assert.ThrowsAsync<AuthenticationException>(() => clientAuth.WaitAsync(TimeSpan.FromSeconds(30)));
                    Assert.False(clientSsl.IsAuthenticated);
                }
                else
                {
                    await clientAuth.WaitAsync(TimeSpan.FromSeconds(30));
                    Assert.True(clientSsl.IsAuthenticated);
                    byte[] buf = new byte[1];
                    await Assert.ThrowsAnyAsync<IOException>(async () =>
                    {
                        await clientSsl.WriteAsync(buf).AsTask().WaitAsync(TimeSpan.FromSeconds(30));
                        await clientSsl.ReadAsync(buf).AsTask().WaitAsync(TimeSpan.FromSeconds(30));
                    });
                }
            }
        }

        // TlsSession does NOT wire SslAuthenticationOptions.RemoteCertificateValidator (unlike
        // SslStream, which sets it to SslStream.VerifyRemoteCertificate). The OpenSSL
        // CertVerifyCallback therefore takes the wedge branch (accept-and-defer) even when the
        // caller passes RemoteCertificateValidationCallback on the underlying server options:
        // the callback is only invoked later, by AcceptWithDefaultValidation, after the caller
        // resolves the post-hoc NeedsCertificateValidation suspension. Document that with a
        // test so the API contract is explicit — there is exactly one validation timing on
        // TlsSession (post-hoc), and the SslStream-style in-callback timing is unavailable.
        [Theory]
        [InlineData(SslProtocols.Tls12)]
        [InlineData(SslProtocols.Tls13)]
        public async Task ServerSession_RemoteCertificateValidationCallback_IsInvokedPostHoc(SslProtocols protocol)
        {
            if (protocol == SslProtocols.Tls13 && !PlatformDetection.SupportsTls13)
            {
                // Skip TLS 1.3 rows on platforms where TLS 1.3 is unavailable (macOS SecureTransport,
                // Windows Server 2019 legacy SCHANNEL_CRED path, etc.).
                return;
            }

            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            using X509Certificate2 clientCert = TestCertificates.GetClientCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            int validatorCalls = 0;
            (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
            using (clientStream)
            using (serverStream)
            using (SslStream clientSsl = new SslStream(clientStream, leaveInnerStreamOpen: false, TestHelper.AllowAnyServerCertificate))
            {
                using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions
                {
                    ServerCertificate = serverCert,
                    EnabledSslProtocols = protocol,
                    ClientCertificateRequired = true,
                    RemoteCertificateValidationCallback = (_, _, _, _) =>
                    {
                        Interlocked.Increment(ref validatorCalls);
                        return true;
                    },
                });
                using TlsBufferSession session = NewBufferSession(ctx);

                Task clientAuth = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = serverName,
                    EnabledSslProtocols = protocol,
                    ClientCertificates = new X509CertificateCollection { clientCert },
                    RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
                });
                Task serverHandshake = DriveHandshakeAsync(session, serverStream);
                await Task.WhenAll(clientAuth, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));

                // The callback is invoked exactly once, via AcceptWithDefaultValidation inside
                // DriveHandshakeAsync's NeedsCertificateValidation branch — not from within the
                // OpenSSL CertVerifyCallback during the wire handshake.
                Assert.Equal(1, validatorCalls);
                Assert.True(session.IsHandshakeComplete);
                Assert.True(clientSsl.IsAuthenticated);
            }
        }

        // TlsSession server rejects the presented client cert post-hoc via
        // SetRemoteCertificateValidationResult on NeedsCertificateValidation. On OpenSSL 3.x
        // SSL_set_retry_verify is not honored for the peer-cert verification callback on a
        // server SSL (the callback is not re-entered), so CertVerifyCallback takes the
        // accept-and-defer branch on the server path. The wire handshake therefore completes
        // before the caller's verdict is known.
        //
        // Documented current behavior (mirrors SslStreamServer_RejectsClientCert_... only for
        // the server-side fault surfacing; the client will NOT see a fatal alert until upstream
        // OpenSSL gains server-side retry-verify support):
        // - Both TLS 1.2 and 1.3: client's AuthenticateAsClientAsync completes; the reject
        //   surfaces on the server as AuthenticationException when the caller invokes
        //   Encrypt/Decrypt after SetRemoteCertificateValidationResult(errors).
        // - The client observes an EndOfStream/IOException only when it attempts I/O after
        //   the server closes the transport (post-hoc, not mid-handshake).
        //
        // Once the OpenSSL fix lands, this test should be tightened to assert an
        // AuthenticationException on the client side (TLS 1.2) or on first I/O (TLS 1.3),
        // matching SslStreamServer_RejectsClientCert_ClientObservesAlert.
        [Theory]
        [InlineData(SslProtocols.Tls12)]
        [InlineData(SslProtocols.Tls13)]
        public async Task ServerSession_ExternalValidation_RejectsClientCert_ServerFaultsPostHoc(SslProtocols protocol)
        {
            if (protocol == SslProtocols.Tls13 && !PlatformDetection.SupportsTls13)
            {
                // Skip TLS 1.3 rows on platforms where TLS 1.3 is unavailable (macOS SecureTransport,
                // Windows Server 2019 legacy SCHANNEL_CRED path, etc.).
                return;
            }

            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            using X509Certificate2 clientCert = TestCertificates.GetClientCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
            using (clientStream)
            using (serverStream)
            using (SslStream clientSsl = new SslStream(clientStream, leaveInnerStreamOpen: false, TestHelper.AllowAnyServerCertificate))
            {
                using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions
                {
                    ServerCertificate = serverCert,
                    EnabledSslProtocols = protocol,
                    ClientCertificateRequired = true,
                    // No RemoteCertificateValidationCallback — caller drives validation externally.
                });
                using TlsBufferSession session = NewBufferSession(ctx);

                Task clientAuth = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = serverName,
                    EnabledSslProtocols = protocol,
                    ClientCertificates = new X509CertificateCollection { clientCert },
                    RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
                });

                bool suspensionObserved = false;
                string? observedClientCertThumbprint = null;
                Exception? serverFault = null;
                Task serverHandshake = Task.Run(async () =>
                {
                    try
                    {
                        await DriveHandshakeWithExternalValidationAsync(
                            session, serverStream,
                            onSuspend: () =>
                            {
                                suspensionObserved = true;
                                // Capture the thumbprint before SetRemoteCertificateValidationResult
                                // disposes the pending cert on the reject path.
                                using (X509Certificate2? observed = session.GetRemoteCertificate())
                                {
                                    observedClientCertThumbprint = observed?.Thumbprint;
                                }
                                session.SetRemoteCertificateValidationResult(SslPolicyErrors.RemoteCertificateChainErrors);
                            });
                    }
                    catch (AuthenticationException ex) { serverFault = ex; }
                });

                // Client's handshake completes on both TLS versions today (upstream OpenSSL
                // limitation; the caller's server-side rejection cannot inject a mid-handshake
                // alert). Give the client a moment to finish and don't assert on it.
                await clientAuth.WaitAsync(TimeSpan.FromSeconds(30));

                await serverHandshake.WaitAsync(TimeSpan.FromSeconds(30));
                Assert.True(suspensionObserved, "Server never observed NeedsCertificateValidation.");
                Assert.NotNull(observedClientCertThumbprint);
                Assert.Equal(clientCert.Thumbprint, observedClientCertThumbprint);

                // Server-side, the rejection MUST surface as AuthenticationException on the
                // next session operation. If the DriveHandshakeWithExternalValidationAsync
                // helper already threw, we captured it; otherwise assert on an Encrypt call.
                if (serverFault is null)
                {
                    byte[] pt = "blocked"u8.ToArray();
                    byte[] ct = new byte[CipherBufSize];
                    serverFault = Assert.Throws<AuthenticationException>(() => session.Write(pt, ct, out _, out _));
                }

                // The fault message carries the caller's verdict, like SslStream's.
                Assert.Contains(nameof(SslPolicyErrors.RemoteCertificateChainErrors), serverFault.Message);
                Assert.DoesNotContain("{0}", serverFault.Message);
            }
        }
        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsNotWindows))]
        [InlineData(SslProtocols.Tls12)]
        [InlineData(SslProtocols.Tls13)]
        public async Task ClientSession_WantCredentials_SetClientCertificateContext_ResumesHandshake(SslProtocols protocol)
        {
            if (protocol == SslProtocols.Tls13 && !PlatformDetection.SupportsTls13)
            {
                return;
            }

            // Server (SslStream) demands a client certificate. The client TlsContext is
            // created without one, so ProcessHandshake must surface WantCredentials when
            // the CertificateRequest arrives. Supplying an SslStreamCertificateContext via
            // SetClientCertificateContext and re-entering ProcessHandshake with empty input
            // must resume the handshake to completion and deliver the cert to the server.
            // SChannel resolves client credentials up-front via AcquireCredentialsHandle
            // and never surfaces CredentialsNeeded; this flow is OpenSSL and SecureTransport only.
            //
            // AllowTlsResume is disabled on both peers so a session cached by a sibling
            // parallel test cannot let this client resume and skip the CertificateRequest.
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            using X509Certificate2 clientCert = TestCertificates.GetClientCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            X509Certificate2? observedClientCert = null;

            (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
            using (clientStream)
            using (serverStream)
            using (SslStream serverSsl = new SslStream(serverStream, leaveInnerStreamOpen: false))
            {
                Task serverHandshake = serverSsl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificate = serverCert,
                    EnabledSslProtocols = protocol,
                    AllowTlsResume = false,
                    ClientCertificateRequired = true,
                    RemoteCertificateValidationCallback = (s, c, ch, e) =>
                    {
                        observedClientCert = c as X509Certificate2;
                        return true;
                    },
                });

                using TlsContext ctx = TlsContext.CreateClient(new SslClientAuthenticationOptions
                {
                    TargetHost = serverName,
                    EnabledSslProtocols = protocol,
                    AllowTlsResume = false,
                    RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
                });
                using TlsBufferSession session = NewBufferSession(ctx);

                int wantCredentialsCount = 0;
                Task clientHandshake = Task.Run(async () =>
                {
                    byte[] netIn = ArrayPool<byte>.Shared.Rent(CipherBufSize);
                    byte[] netOut = ArrayPool<byte>.Shared.Rent(CipherBufSize);
                    int inUsed = 0;
                    try
                    {
                        while (!session.IsHandshakeComplete)
                        {
                            TlsOperationStatus status = session.Handshake(
                                netIn.AsSpan(0, inUsed),
                                netOut,
                                out int consumed,
                                out int produced);

                            if (consumed > 0)
                            {
                                if (consumed < inUsed)
                                {
                                    Buffer.BlockCopy(netIn, consumed, netIn, 0, inUsed - consumed);
                                }
                                inUsed -= consumed;
                            }

                            if (produced > 0)
                            {
                                await clientStream.WriteAsync(netOut.AsMemory(0, produced));
                                await clientStream.FlushAsync();
                            }

                            switch (status)
                            {
                                case TlsOperationStatus.Complete:
                                    continue;

                                case TlsOperationStatus.NeedsCertificateValidation:
                                    session.AcceptWithDefaultValidation();
                                    continue;

                                case TlsOperationStatus.CertificateRequested:
                                    wantCredentialsCount++;
                                    // GetAcceptableIssuers should not throw while suspended on WantCredentials.
                                    // The server in this test does not configure SslCertificateTrust, so the
                                    // returned list is platform-dependent: OpenSSL omits the CA hints entirely
                                    // (null), SChannel may surface an empty hint set (null per our contract).
                                    IReadOnlyList<string>? issuers = session.GetAcceptableIssuers();
                                    Assert.True(issuers is null || issuers.Count > 0);
                                    session.SetClientCertificateContext(
                                        SslStreamCertificateContext.Create(clientCert, additionalCertificates: null));
                                    continue;

                                case TlsOperationStatus.DestinationTooSmall:
                                    await DrainAsync(session, clientStream, netOut);
                                    continue;

                                case TlsOperationStatus.NeedMoreData:
                                    int r = await clientStream.ReadAsync(netIn.AsMemory(inUsed));
                                    if (r == 0)
                                    {
                                        throw new IOException("Unexpected EOF during handshake.");
                                    }
                                    inUsed += r;
                                    continue;

                                case TlsOperationStatus.Closed:
                                    throw new IOException("Peer closed connection during handshake.");
                            }
                        }
                    }
                    finally
                    {
                        ArrayPool<byte>.Shared.Return(netIn);
                        ArrayPool<byte>.Shared.Return(netOut);
                    }
                });

                await Task.WhenAll(clientHandshake, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));

                Assert.True(session.IsHandshakeComplete);
                Assert.Equal(1, wantCredentialsCount);
                Assert.NotNull(observedClientCert);
                Assert.Equal(clientCert.Thumbprint, observedClientCert!.Thumbprint);
            }
        }

        [Theory]
        [InlineData(SslProtocols.Tls12)]
        [InlineData(SslProtocols.Tls13)]
        public async Task ClientSession_ConfiguredClientCertificate_SentWhenServerRequestsIt(SslProtocols protocol)
        {
            if (protocol == SslProtocols.Tls13 && !PlatformDetection.SupportsTls13)
            {
                return;
            }

            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            using X509Certificate2 clientCert = TestCertificates.GetClientCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            X509Certificate2? observedClientCert = null;

            (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
            using (clientStream)
            using (serverStream)
            using (SslStream serverSsl = new SslStream(serverStream, leaveInnerStreamOpen: false))
            {
                Task serverHandshake = serverSsl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificate = serverCert,
                    EnabledSslProtocols = protocol,
                    AllowTlsResume = false,
                    ClientCertificateRequired = true,
                    RemoteCertificateValidationCallback = (s, c, ch, e) =>
                    {
                        observedClientCert = c as X509Certificate2;
                        return true;
                    },
                });

                using TlsContext ctx = TlsContext.CreateClient(new SslClientAuthenticationOptions
                {
                    TargetHost = serverName,
                    ClientCertificateContext = SslStreamCertificateContext.Create(clientCert, additionalCertificates: null),
                    EnabledSslProtocols = protocol,
                    AllowTlsResume = false,
                    RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
                });
                using TlsBufferSession session = NewBufferSession(ctx);

                Task clientHandshake = DriveHandshakeWithExternalValidationAsync(
                    session, clientStream, onSuspend: () => session.AcceptWithDefaultValidation());
                await TestConfiguration.WhenAllOrAnyFailedWithTimeout(clientHandshake, serverHandshake);

                Assert.True(session.IsHandshakeComplete);
                Assert.NotNull(observedClientCert);
                Assert.Equal(clientCert.Thumbprint, observedClientCert!.Thumbprint);
            }
        }

        [Fact]
        public async Task ServerSession_OptionalClientCert_NoCertSent_HandshakeCompletesWithoutValidatorCall()
        {
            // Server: ClientCertificateRequired = false, client sends no certificate.
            // Matches SslStream semantics: when a user RemoteCertificateValidationCallback is
            // supplied, it is invoked once with a null certificate and RemoteCertificateNotAvailable
            // so the caller can decide whether to accept the anonymous client. GetRemoteCertificate
            // returns null because no peer certificate was exchanged.
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            int validatorCalls = 0;
            X509Certificate? observedCert = null;
            SslPolicyErrors observedErrors = SslPolicyErrors.None;

            (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
            using (clientStream)
            using (serverStream)
            using (SslStream clientSsl = new SslStream(clientStream, leaveInnerStreamOpen: false, TestHelper.AllowAnyServerCertificate))
            {
                using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions
                {
                    ServerCertificate = serverCert,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    ClientCertificateRequired = false,
                    RemoteCertificateValidationCallback = (s, c, ch, e) =>
                    {
                        Interlocked.Increment(ref validatorCalls);
                        observedCert = c;
                        observedErrors = e;
                        return true;
                    },
                });
                using TlsBufferSession session = NewBufferSession(ctx);

                Task clientHandshake = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = serverName,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                });
                Task serverHandshake = DriveHandshakeAsync(session, serverStream);
                await Task.WhenAll(clientHandshake, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));

                Assert.True(session.IsHandshakeComplete);
                Assert.Equal(1, validatorCalls);
                Assert.Null(observedCert);
                Assert.Equal(SslPolicyErrors.RemoteCertificateNotAvailable, observedErrors);
                Assert.Null(session.GetRemoteCertificate());
            }
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.OSX, "SecureTransport does not expose the Finished messages required for the Unique channel binding.")]
        public async Task ServerSession_ChannelBinding_MatchesSslStreamClient()
        {
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
            using (clientStream)
            using (serverStream)
            using (SslStream clientSsl = new SslStream(clientStream, leaveInnerStreamOpen: false, TestHelper.AllowAnyServerCertificate))
            {
                using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions
                {
                    ServerCertificate = serverCert,
                    EnabledSslProtocols = SslProtocols.Tls12,
                    ClientCertificateRequired = false,
                });
                using TlsBufferSession session = NewBufferSession(ctx);

                Task clientHandshake = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = serverName,
                    EnabledSslProtocols = SslProtocols.Tls12,
                    RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
                });
                Task serverHandshake = DriveHandshakeAsync(session, serverStream);
                await Task.WhenAll(clientHandshake, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));

                using ChannelBinding? serverBinding = session.GetChannelBinding(ChannelBindingKind.Unique);
                using ChannelBinding? clientBinding = clientSsl.TransportContext?.GetChannelBinding(ChannelBindingKind.Unique);

                Assert.NotNull(serverBinding);
                Assert.NotNull(clientBinding);
                Assert.False(serverBinding!.IsInvalid);
                Assert.Equal(clientBinding!.Size, serverBinding.Size);

                byte[] s = new byte[serverBinding.Size];
                byte[] c = new byte[clientBinding.Size];
                // SAFETY: To be audited
                unsafe
                {
                    System.Runtime.InteropServices.Marshal.Copy(serverBinding.DangerousGetHandle(), s, 0, s.Length);
                    System.Runtime.InteropServices.Marshal.Copy(clientBinding.DangerousGetHandle(), c, 0, c.Length);
                }
                Assert.Equal(c, s);

                using ChannelBinding? serverEndpoint = session.GetChannelBinding(ChannelBindingKind.Endpoint);
                using ChannelBinding? clientEndpoint = clientSsl.TransportContext?.GetChannelBinding(ChannelBindingKind.Endpoint);

                Assert.NotNull(serverEndpoint);
                Assert.NotNull(clientEndpoint);
                Assert.False(serverEndpoint!.IsInvalid);
                Assert.Equal(clientEndpoint!.Size, serverEndpoint.Size);

                byte[] se = new byte[serverEndpoint.Size];
                byte[] ce = new byte[clientEndpoint.Size];
                // SAFETY: To be audited
                unsafe
                {
                    System.Runtime.InteropServices.Marshal.Copy(serverEndpoint.DangerousGetHandle(), se, 0, se.Length);
                    System.Runtime.InteropServices.Marshal.Copy(clientEndpoint.DangerousGetHandle(), ce, 0, ce.Length);
                }
                Assert.Equal(ce, se);
            }
        }

        // Pure in-memory TlsSession <-> TlsSession exchange. The test runs both
        // TLS 1.2 and TLS 1.3 to exercise the post-handshake record path.
        //
        // TLS 1.3 note: after the server consumes the client Finished, OpenSSL
        // emits one or more NewSessionTicket records on the server->client side.
        // The client MUST process those (via Decrypt) before its first Encrypt
        // call -- otherwise OpenSSL on the client side has not yet finalized
        // its write-key transition from client_handshake_traffic_secret to
        // client_application_traffic_secret, and the server (which has already
        // transitioned its read key) rejects the resulting ciphertext as
        // "decryption failed or bad record mac". In real network deployments
        // the client's receive pump consumes these bytes naturally; in this
        // synchronous in-memory loop we drain them explicitly below.
        [Theory]
        [InlineData(SslProtocols.Tls12)]
        [InlineData(SslProtocols.Tls13)]
        public void TwoSessions_HandshakeAndPingPong_InMemory_Succeeds(SslProtocols protocols)
        {
            if (protocols == SslProtocols.Tls13 && !PlatformDetection.SupportsTls13)
            {
                // Skip TLS 1.3 rows on platforms where TLS 1.3 is unavailable (macOS SecureTransport,
                // Windows Server 2019 legacy SCHANNEL_CRED path, etc.).
                return;
            }

            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            using TlsContext serverCtx = TlsContext.CreateServer(new SslServerAuthenticationOptions
            {
                ServerCertificate = serverCert,
                EnabledSslProtocols = protocols,
                ClientCertificateRequired = false,
            });
            using TlsContext clientCtx = TlsContext.CreateClient(new SslClientAuthenticationOptions
            {
                TargetHost = serverName,
                EnabledSslProtocols = protocols,
                RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
            });

            using TlsBufferSession server = NewBufferSession(serverCtx);
            using TlsBufferSession client = NewBufferSession(clientCtx);

            byte[] cToS = new byte[CipherBufSize]; int cToSLen = 0;
            byte[] sToC = new byte[CipherBufSize]; int sToCLen = 0;

            for (int round = 0; round < 32 && (!client.IsHandshakeComplete || !server.IsHandshakeComplete); round++)
            {
                StepHandshakeInMemory(client, sToC, ref sToCLen, cToS, ref cToSLen);
                StepHandshakeInMemory(server, cToS, ref cToSLen, sToC, ref sToCLen);
            }

            Assert.True(client.IsHandshakeComplete);
            Assert.True(server.IsHandshakeComplete);
            Assert.Equal(client.NegotiatedProtocol, server.NegotiatedProtocol);
            Assert.Equal(protocols, client.NegotiatedProtocol);

            // Both endpoints must agree on the negotiated cipher suite. We deliberately do
            // not assert a non-default value here: on Windows SChannel only reports the suite
            // when the SECPKG_ATTR_CIPHER_INFO query succeeds and otherwise leaves it at the
            // default, so a non-default assertion would be too strict for a generic handshake
            // test. This mirrors SslStream's own handshake tests, which assert agreement and
            // gate specific cipher-suite checks on a platform/capability guard.
            Assert.Equal(client.NegotiatedCipherSuite, server.NegotiatedCipherSuite);

            // Drain any leftover server->client post-handshake bytes (TLS 1.3 NST)
            // through the client before exchanging app data. See comment above.
            DrainAppDataInto(client, sToC, ref sToCLen);

            byte[] ping = "PING from client"u8.ToArray();
            byte[] pong = "PONG from server"u8.ToArray();

            Assert.Equal(ping, RoundtripRecord(client, server, ping));
            Assert.Equal(pong, RoundtripRecord(server, client, pong));
        }

        private static void DrainAppDataInto(TlsBufferSession session, byte[] cipher, ref int cipherLen)
        {
            byte[] scratch = new byte[CipherBufSize];
            while (cipherLen > 0)
            {
                session.Read(
                    cipher.AsSpan(0, cipherLen), scratch, out int consumed, out _);
                if (consumed == 0)
                {
                    break;
                }
                if (consumed < cipherLen)
                {
                    Buffer.BlockCopy(cipher, consumed, cipher, 0, cipherLen - consumed);
                }
                cipherLen -= consumed;
            }
        }

        // TlsSession driven against a real non-blocking Socket (Socket.Blocking=false).
        // The peer is a plain SslStream over a NetworkStream. This exercises the
        // "give me raw socket bytes, I don't care about your I/O model" contract:
        // TlsSession sees only Send/Receive returning WouldBlock and never blocks
        // on I/O itself.
        [Fact]
        public async Task ServerSession_OnNonBlockingSocket_AgainstSslStreamClient_Succeeds()
        {
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            (Socket clientSocket, Socket serverSocket) = await CreateLoopbackSocketPairAsync();
            serverSocket.Blocking = false;

            using (clientSocket)
            using (serverSocket)
            using (NetworkStream clientNetStream = new NetworkStream(clientSocket, ownsSocket: false))
            using (SslStream clientSsl = new SslStream(clientNetStream, leaveInnerStreamOpen: true, TestHelper.AllowAnyServerCertificate))
            {
                using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions
                {
                    ServerCertificate = serverCert,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    ClientCertificateRequired = false,
                });
                using TlsBufferSession session = NewBufferSession(ctx);

                Task clientHandshake = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = serverName,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
                });

                Task serverHandshake = Task.Run(() => DriveHandshakeNonBlocking(session, serverSocket));

                await Task.WhenAll(clientHandshake, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));

                Assert.True(session.IsHandshakeComplete);
                Assert.True(clientSsl.IsAuthenticated);

                byte[] ping = "PING over non-blocking socket"u8.ToArray();
                byte[] pong = "PONG over non-blocking socket"u8.ToArray();

                Task clientWrite = clientSsl.WriteAsync(ping).AsTask();
                byte[] got = await Task.Run(() => ReadOnePlaintextNonBlocking(session, serverSocket, ping.Length))
                                       .WaitAsync(TimeSpan.FromSeconds(30));
                await clientWrite;
                Assert.Equal(ping, got);

                await Task.Run(() => WritePlaintextNonBlocking(session, serverSocket, pong))
                          .WaitAsync(TimeSpan.FromSeconds(30));
                byte[] back = new byte[pong.Length];
                int n = 0;
                while (n < back.Length)
                {
                    int r = await clientSsl.ReadAsync(back.AsMemory(n));
                    Assert.True(r > 0);
                    n += r;
                }
                Assert.Equal(pong, back);
            }
        }

        private static async Task<(Socket Client, Socket Server)> CreateLoopbackSocketPairAsync()
        {
            using Socket listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            listener.Bind(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0));
            listener.Listen(1);

            Socket client = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            Task<Socket> acceptTask = listener.AcceptAsync();
            await client.ConnectAsync(listener.LocalEndPoint!);
            Socket server = await acceptTask;
            client.NoDelay = true;
            server.NoDelay = true;
            return (client, server);
        }

        private static void DriveHandshakeNonBlocking(TlsBufferSession session, Socket socket)
        {
            byte[] netIn = new byte[CipherBufSize];
            byte[] netOut = new byte[CipherBufSize];
            int inUsed = 0;

            while (!session.IsHandshakeComplete)
            {
                TlsOperationStatus status = session.Handshake(
                    netIn.AsSpan(0, inUsed), netOut, out int consumed, out int produced);

                if (consumed > 0)
                {
                    if (consumed < inUsed)
                    {
                        Buffer.BlockCopy(netIn, consumed, netIn, 0, inUsed - consumed);
                    }
                    inUsed -= consumed;
                }

                if (produced > 0)
                {
                    NonBlockingSendAll(socket, netOut, 0, produced);
                }

                switch (status)
                {
                    case TlsOperationStatus.Complete:
                        continue;
                    case TlsOperationStatus.NeedsCertificateValidation:
                        session.AcceptWithDefaultValidation();
                        continue;
                    case TlsOperationStatus.DestinationTooSmall:
                        DrainPending(session, socket, netOut);
                        continue;
                    case TlsOperationStatus.NeedMoreData:
                        inUsed += NonBlockingReceiveSome(socket, netIn, inUsed);
                        continue;
                    case TlsOperationStatus.Closed:
                        throw new IOException("Peer closed connection during handshake.");
                }
            }
        }

        private static byte[] ReadOnePlaintextNonBlocking(TlsBufferSession session, Socket socket, int expectedLength)
        {
            byte[] netIn = new byte[CipherBufSize];
            byte[] plain = new byte[CipherBufSize];
            int inUsed = 0;

            while (true)
            {
                TlsOperationStatus status = session.Read(
                    netIn.AsSpan(0, inUsed), plain, out int consumed, out int produced);

                if (consumed > 0)
                {
                    if (consumed < inUsed)
                    {
                        Buffer.BlockCopy(netIn, consumed, netIn, 0, inUsed - consumed);
                    }
                    inUsed -= consumed;
                }

                if (produced > 0)
                {
                    Assert.Equal(expectedLength, produced);
                    return plain.AsSpan(0, produced).ToArray();
                }

                switch (status)
                {
                    case TlsOperationStatus.Complete:
                        continue;
                    case TlsOperationStatus.NeedMoreData:
                        inUsed += NonBlockingReceiveSome(socket, netIn, inUsed);
                        continue;
                    case TlsOperationStatus.DestinationTooSmall:
                        DrainPending(session, socket, new byte[CipherBufSize]);
                        continue;
                    case TlsOperationStatus.Closed:
                        throw new IOException("Connection closed while reading plaintext.");
                }
            }
        }

        private static void WritePlaintextNonBlocking(TlsBufferSession session, Socket socket, ReadOnlySpan<byte> data)
        {
            byte[] outBuf = new byte[CipherBufSize];
            int sent = 0;
            while (sent < data.Length)
            {
                TlsOperationStatus status = session.Write(
                    data.Slice(sent), outBuf, out int consumed, out int produced);
                sent += consumed;
                if (produced > 0)
                {
                    NonBlockingSendAll(socket, outBuf, 0, produced);
                }
                if (status == TlsOperationStatus.DestinationTooSmall)
                {
                    DrainPending(session, socket, outBuf);
                }
            }
        }

        private static void DrainPending(TlsBufferSession session, Socket socket, byte[] scratch)
        {
            while (session.HasPendingOutput)
            {
                session.DrainPendingOutput(scratch, out int n);
                if (n > 0)
                {
                    NonBlockingSendAll(socket, scratch, 0, n);
                }
            }
        }

        private static void NonBlockingSendAll(Socket socket, byte[] buffer, int offset, int count)
        {
            while (count > 0)
            {
                try
                {
                    int n = socket.Send(buffer, offset, count, SocketFlags.None);
                    offset += n;
                    count -= n;
                }
                catch (SocketException ex) when (ex.SocketErrorCode == SocketError.WouldBlock)
                {
                    socket.Poll(-1, SelectMode.SelectWrite);
                }
            }
        }

        private static int NonBlockingReceiveSome(Socket socket, byte[] buffer, int offset)
        {
            while (true)
            {
                try
                {
                    int n = socket.Receive(buffer, offset, buffer.Length - offset, SocketFlags.None);
                    if (n == 0)
                    {
                        throw new IOException("Unexpected EOF.");
                    }
                    return n;
                }
                catch (SocketException ex) when (ex.SocketErrorCode == SocketError.WouldBlock)
                {
                    socket.Poll(-1, SelectMode.SelectRead);
                }
            }
        }

        [Fact]
        public async Task ClientSession_AgainstSslStreamServer_HandshakeAndPingPong_Succeeds()
        {
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
            using (clientStream)
            using (serverStream)
            using (SslStream serverSsl = new SslStream(serverStream, leaveInnerStreamOpen: false))
            {
                using TlsContext ctx = TlsContext.CreateClient(new SslClientAuthenticationOptions
                {
                    TargetHost = serverName,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
                });
                using TlsBufferSession session = NewBufferSession(ctx);

                Task serverHandshake = serverSsl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificate = serverCert,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    ClientCertificateRequired = false,
                });
                Task clientHandshake = DriveHandshakeAsync(session, clientStream);

                await Task.WhenAll(clientHandshake, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));

                Assert.True(session.IsHandshakeComplete);
                Assert.True(serverSsl.IsAuthenticated);
                Assert.True(session.NegotiatedProtocol is SslProtocols.Tls12 or SslProtocols.Tls13);

                byte[] ping = "PING"u8.ToArray();
                byte[] pong = "PONG"u8.ToArray();

                await WritePlaintextAsync(session, clientStream, ping);
                byte[] gotByServer = new byte[ping.Length];
                int n = 0;
                while (n < gotByServer.Length)
                {
                    int r = await serverSsl.ReadAsync(gotByServer.AsMemory(n));
                    Assert.True(r > 0);
                    n += r;
                }
                Assert.Equal(ping, gotByServer);

                Task serverWrite = serverSsl.WriteAsync(pong).AsTask();
                byte[] gotByClient = await ReadOnePlaintextRecordAsync(session, clientStream, expectedLength: pong.Length);
                await serverWrite;
                Assert.Equal(pong, gotByClient);
            }
        }

        // Mirror of ServerSession_MutualAuth_InitialHandshake_InvokesValidator for the client:
        // a user RemoteCertificateValidationCallback set on the client session must be invoked
        // exactly once during the handshake and must receive the server certificate, a non-null
        // chain, and sslPolicyErrors reflecting that a certificate was surfaced. Returning true
        // accepts the connection, after which application data flows.
        [Theory]
        [InlineData(SslProtocols.Tls12)]
        [InlineData(SslProtocols.Tls13)]
        public async Task ClientSession_RemoteCertificateValidationCallback_InvokedWithServerCert(SslProtocols protocol)
        {
            if (protocol == SslProtocols.Tls13 && !PlatformDetection.SupportsTls13)
            {
                return;
            }

            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            int validatorCalls = 0;
            X509Certificate2? observedServerCert = null;
            X509Chain? observedChain = null;
            SslPolicyErrors observedErrors = SslPolicyErrors.RemoteCertificateNotAvailable;

            (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
            using (clientStream)
            using (serverStream)
            using (SslStream serverSsl = new SslStream(serverStream, leaveInnerStreamOpen: false))
            {
                using TlsContext ctx = TlsContext.CreateClient(new SslClientAuthenticationOptions
                {
                    TargetHost = serverName,
                    EnabledSslProtocols = protocol,
                    RemoteCertificateValidationCallback = (s, c, ch, e) =>
                    {
                        validatorCalls++;
                        observedServerCert = c as X509Certificate2;
                        observedChain = ch;
                        observedErrors = e;
                        return true;
                    },
                });
                using TlsBufferSession session = NewBufferSession(ctx);

                Task serverHandshake = serverSsl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificate = serverCert,
                    EnabledSslProtocols = protocol,
                    ClientCertificateRequired = false,
                });
                Task clientHandshake = DriveHandshakeAsync(session, clientStream);

                await Task.WhenAll(clientHandshake, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));

                Assert.True(session.IsHandshakeComplete);
                Assert.True(serverSsl.IsAuthenticated);
                Assert.Equal(1, validatorCalls);
                Assert.NotNull(observedServerCert);
                Assert.Equal(serverCert.Thumbprint, observedServerCert!.Thumbprint);
                Assert.NotNull(observedChain);
                // TargetHost matches the certificate and a certificate was supplied, so neither the
                // "no certificate" nor the "name mismatch" policy error may be present. (Chain-trust
                // errors are host-dependent since the test chain isn't in the trust store, so they
                // are intentionally not asserted here.)
                Assert.Equal(SslPolicyErrors.None, observedErrors & SslPolicyErrors.RemoteCertificateNotAvailable);
                Assert.Equal(SslPolicyErrors.None, observedErrors & SslPolicyErrors.RemoteCertificateNameMismatch);

                using X509Certificate2? remote = session.GetRemoteCertificate();
                Assert.NotNull(remote);
                Assert.Equal(serverCert.Thumbprint, remote!.Thumbprint);

                byte[] ping = "PING validator"u8.ToArray();
                await WritePlaintextAsync(session, clientStream, ping);
                byte[] got = new byte[ping.Length];
                int n = 0;
                while (n < got.Length)
                {
                    int r = await serverSsl.ReadAsync(got.AsMemory(n));
                    Assert.True(r > 0);
                    n += r;
                }
                Assert.Equal(ping, got);
            }
        }

        // ── External certificate validation ───────────────────────────────

        [Fact]
        public async Task ClientSession_ExternalCertificateValidation_SuspendsAndAccepts()
        {
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
            using (clientStream)
            using (serverStream)
            using (SslStream serverSsl = new SslStream(serverStream, leaveInnerStreamOpen: false))
            {
                using TlsContext ctx = TlsContext.CreateClient(new SslClientAuthenticationOptions
                {
                    TargetHost = serverName,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    // Intentionally no RemoteCertificateValidationCallback — caller drives validation externally.
                });
                using TlsBufferSession session = NewBufferSession(ctx);

                Task serverHandshake = serverSsl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificate = serverCert,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    ClientCertificateRequired = false,
                });

                bool suspensionObserved = false;
                X509Certificate2? observedRemoteCert = null;
                Task clientHandshake = Task.Run(async () =>
                {
                    await DriveHandshakeWithExternalValidationAsync(
                        session, clientStream,
                        onSuspend: () =>
                        {
                            suspensionObserved = true;
                            observedRemoteCert = session.GetRemoteCertificate();
                            session.SetRemoteCertificateValidationResult(SslPolicyErrors.None);
                        });
                });

                await Task.WhenAll(clientHandshake, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));

                Assert.True(suspensionObserved, "Caller never observed NeedsCertificateValidation.");
                Assert.NotNull(observedRemoteCert);
                Assert.Equal(serverCert.Thumbprint, observedRemoteCert!.Thumbprint);
                Assert.True(session.IsHandshakeComplete);
                Assert.True(serverSsl.IsAuthenticated);

                // After accepting, Encrypt/Decrypt must work normally.
                byte[] ping = "PING external"u8.ToArray();
                await WritePlaintextAsync(session, clientStream, ping);
                byte[] got = new byte[ping.Length];
                int n = 0;
                while (n < got.Length)
                {
                    int r = await serverSsl.ReadAsync(got.AsMemory(n));
                    Assert.True(r > 0);
                    n += r;
                }
                Assert.Equal(ping, got);

                observedRemoteCert?.Dispose();
            }
        }

        [Theory]
        [InlineData(false, null)]
        [InlineData(false, true)]
        [InlineData(false, false)]
        [InlineData(true, null)]
        [InlineData(true, true)]
        [InlineData(true, false)]
        public async Task AcceptWithDefaultValidation_CertificateContextTrust_HonorsChainPolicy(bool isServer, bool? chainPolicyTrustsPeer)
        {
            const string serverName = "localhost";
            using TestCertificates.PkiHolder localPki = TestCertificates.GenerateCertificates(
                serverName,
                testName: $"{nameof(AcceptWithDefaultValidation_CertificateContextTrust_HonorsChainPolicy)}_local",
                serverCertificate: isServer);
            using TestCertificates.PkiHolder peerPki = TestCertificates.GenerateCertificates(
                serverName,
                testName: $"{nameof(AcceptWithDefaultValidation_CertificateContextTrust_HonorsChainPolicy)}_peer",
                serverCertificate: !isServer);

            X509Certificate2 peerRoot = peerPki.IssuerChain[peerPki.IssuerChain.Count - 1];
            SslCertificateTrust trust = SslCertificateTrust.CreateForX509Collection(
                new X509Certificate2Collection(peerRoot));
            SslStreamCertificateContext certificateContext = SslStreamCertificateContext.Create(
                localPki.EndEntity, localPki.IssuerChain, offline: true, trust: trust);
            SslStreamCertificateContext peerCertificateContext = SslStreamCertificateContext.Create(
                peerPki.EndEntity, peerPki.IssuerChain, offline: true);

            X509ChainPolicy? chainPolicy = null;
            if (chainPolicyTrustsPeer is bool trustsPeer)
            {
                chainPolicy = new X509ChainPolicy
                {
                    TrustMode = trustsPeer ? X509ChainTrustMode.CustomRootTrust : X509ChainTrustMode.System,
                    RevocationMode = X509RevocationMode.NoCheck,
                    DisableCertificateDownloads = true,
                };
                if (trustsPeer)
                {
                    chainPolicy.CustomTrustStore.Add(peerRoot);
                }
            }

            // Accept policy errors so the untrusted-policy cases can finish the handshake.
            RemoteCertificateValidationCallback? validationCallback =
                chainPolicyTrustsPeer is false ? TestHelper.AllowAnyServerCertificate : null;
            using TlsContext ctx = isServer
                ? TlsContext.CreateServer(new SslServerAuthenticationOptions
                {
                    ServerCertificateContext = certificateContext,
                    ClientCertificateRequired = true,
                    EnabledSslProtocols = SslProtocols.Tls12,
                    AllowTlsResume = false,
                    CertificateChainPolicy = chainPolicy,
                    RemoteCertificateValidationCallback = validationCallback,
                })
                : TlsContext.CreateClient(new SslClientAuthenticationOptions
                {
                    TargetHost = serverName,
                    ClientCertificateContext = certificateContext,
                    EnabledSslProtocols = SslProtocols.Tls12,
                    AllowTlsResume = false,
                    CertificateChainPolicy = chainPolicy,
                    RemoteCertificateValidationCallback = validationCallback,
                });
            using TlsBufferSession session = NewBufferSession(ctx);

            (Stream sessionStream, Stream peerStream) = TestHelper.GetConnectedStreams();
            using (sessionStream)
            using (peerStream)
            using (SslStream peer = new SslStream(peerStream, leaveInnerStreamOpen: false, TestHelper.AllowAnyServerCertificate))
            {
                Task peerHandshake = isServer
                    ? peer.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                    {
                        TargetHost = serverName,
                        ClientCertificateContext = peerCertificateContext,
                        EnabledSslProtocols = SslProtocols.Tls12,
                        AllowTlsResume = false,
                    })
                    : peer.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                    {
                        ServerCertificateContext = peerCertificateContext,
                        EnabledSslProtocols = SslProtocols.Tls12,
                        AllowTlsResume = false,
                    });

                int validationCalls = 0;
                SslPolicyErrors observedErrors = SslPolicyErrors.RemoteCertificateNotAvailable;
                Task sessionHandshake = DriveHandshakeWithExternalValidationAsync(
                    session, sessionStream,
                    onSuspend: () =>
                    {
                        validationCalls++;
                        observedErrors = session.AcceptWithDefaultValidation();
                    });
                await TestConfiguration.WhenAllOrAnyFailedWithTimeout(peerHandshake, sessionHandshake);

                Assert.Equal(1, validationCalls);
                Assert.Equal(
                    chainPolicyTrustsPeer is false ? SslPolicyErrors.RemoteCertificateChainErrors : SslPolicyErrors.None,
                    observedErrors);
                Assert.True(session.IsHandshakeComplete);
                Assert.True(peer.IsAuthenticated);
            }
        }

        [Fact]
        public async Task ClientSession_ExternalCertificateValidation_AcceptWithDefaultValidation_FailsOnUntrustedCert()
        {
            const string serverName = "localhost";
            using TestCertificates.PkiHolder pkiHolder = TestCertificates.GenerateCertificates(serverName);

            (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
            using (clientStream)
            using (serverStream)
            using (SslStream serverSsl = new SslStream(serverStream, leaveInnerStreamOpen: false))
            {
                using TlsContext ctx = TlsContext.CreateClient(new SslClientAuthenticationOptions
                {
                    TargetHost = serverName,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                });
                using TlsBufferSession session = NewBufferSession(ctx);

                Task serverHandshake = serverSsl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificateContext = pkiHolder.CreateSslStreamCertificateContext(),
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    ClientCertificateRequired = false,
                });

                SslPolicyErrors observedErrors = SslPolicyErrors.None;
                Task clientHandshake = Task.Run(async () =>
                {
                    await DriveHandshakeWithExternalValidationAsync(
                        session, clientStream,
                        onSuspend: () =>
                        {
                            X509Certificate2Collection? remoteCertificates = session.GetRemoteCertificates();
                            Assert.NotNull(remoteCertificates);
                            Assert.NotEmpty(remoteCertificates);
                            Assert.Empty(remoteCertificates.Find(
                                X509FindType.FindByThumbprint,
                                pkiHolder.EndEntity.Thumbprint,
                                validOnly: false));
                            observedErrors = session.AcceptWithDefaultValidation();
                        });
                });

                // The server-side handshake will complete (OpenSSL accepted the cert in the
                // CertVerifyCallback), but the client side rejects post-hoc, so any subsequent
                // app-data exchange throws on the client.
                await serverHandshake.WaitAsync(TimeSpan.FromSeconds(30));
                await clientHandshake.WaitAsync(TimeSpan.FromSeconds(30));

                Assert.Equal(SslPolicyErrors.RemoteCertificateChainErrors, observedErrors);

                // Encrypt must now throw because validation reported errors.
                byte[] plain = "should-fail"u8.ToArray();
                byte[] ct = new byte[CipherBufSize];
                Assert.Throws<AuthenticationException>(() =>
                    session.Write(plain, ct, out _, out _));
            }
        }

        [Fact]
        public async Task ClientSession_ExternalValidation_SetResultWithErrors_FaultsSession()
        {
            // Standalone-mode regression: when the caller explicitly rejects via
            // SetRemoteCertificateValidationResult with non-None errors, subsequent
            // session operations (Encrypt and Decrypt) must throw AuthenticationException,
            // regardless of whether the underlying chain itself would have validated.
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
            using (clientStream)
            using (serverStream)
            using (SslStream serverSsl = new SslStream(serverStream, leaveInnerStreamOpen: false))
            {
                using TlsContext ctx = TlsContext.CreateClient(new SslClientAuthenticationOptions
                {
                    TargetHost = serverName,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                });
                using TlsBufferSession session = NewBufferSession(ctx);

                Task serverHandshake = serverSsl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificate = serverCert,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    ClientCertificateRequired = false,
                });

                Task clientHandshake = Task.Run(async () =>
                {
                    await DriveHandshakeWithExternalValidationAsync(
                        session, clientStream,
                        onSuspend: () =>
                        {
                            session.SetRemoteCertificateValidationResult(SslPolicyErrors.RemoteCertificateNameMismatch);
                        });
                });

                await serverHandshake.WaitAsync(TimeSpan.FromSeconds(30));
                await clientHandshake.WaitAsync(TimeSpan.FromSeconds(30));

                byte[] plain = "rejected"u8.ToArray();
                byte[] ct = new byte[CipherBufSize];
                Assert.Throws<AuthenticationException>(() =>
                    session.Write(plain, ct, out _, out _));

                byte[] pt = new byte[CipherBufSize];
                Assert.Throws<AuthenticationException>(() =>
                    session.Read(ct, pt, out _, out _));
            }
        }

        [Fact]
        public async Task ClientSession_ExternalValidation_CallbackRejectsCleanChain_FaultsSession()
        {
            // Regression: a user RemoteCertificateValidationCallback can reject by returning false
            // even when sslPolicyErrors == None. AcceptWithDefaultValidation must treat that as a
            // rejection, not accept the connection.
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
            using (clientStream)
            using (serverStream)
            using (SslStream serverSsl = new SslStream(serverStream, leaveInnerStreamOpen: false))
            {
                using TlsContext ctx = TlsContext.CreateClient(new SslClientAuthenticationOptions
                {
                    TargetHost = serverName,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    // Callback overrides default chain validation, returns false unconditionally,
                    // and reports no policy errors. The session must still reject.
                    RemoteCertificateValidationCallback = (_, _, _, _) => false,
                });
                using TlsBufferSession session = NewBufferSession(ctx);

                Task serverHandshake = serverSsl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificate = serverCert,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    ClientCertificateRequired = false,
                });

                SslPolicyErrors observedErrors = SslPolicyErrors.RemoteCertificateNotAvailable;
                Task clientHandshake = Task.Run(async () =>
                {
                    await DriveHandshakeWithExternalValidationAsync(
                        session, clientStream,
                        onSuspend: () =>
                        {
                            observedErrors = session.AcceptWithDefaultValidation();
                        });
                });

                await serverHandshake.WaitAsync(TimeSpan.FromSeconds(30));
                await clientHandshake.WaitAsync(TimeSpan.FromSeconds(30));

                // AcceptWithDefaultValidation returns the original sslPolicyErrors (None here, since
                // the test cert happens to validate against the trust store on some hosts), but the
                // false return from the user callback must still fault the session.
                Assert.Throws<AuthenticationException>(() =>
                    session.Write("x"u8.ToArray(), new byte[CipherBufSize], out _, out _));

                _ = observedErrors;
            }
        }

        [Fact]
        public void TlsSession_ExternalValidation_SetResultBeforeSuspended_Throws()
        {
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions { ServerCertificate = serverCert });
            using TlsBufferSession session = NewBufferSession(ctx);

            Assert.Throws<InvalidOperationException>(() =>
                session.SetRemoteCertificateValidationResult(SslPolicyErrors.None));
            Assert.Throws<InvalidOperationException>(() =>
                session.AcceptWithDefaultValidation());
        }

        // After a handshake-time AuthenticationException, flush any TLS alert bytes the PAL
        // queued in the session's pending buffer to the wire so the peer observes a fatal
        // alert instead of timing out / seeing handshake-completed.
        private static async Task DrainAfterAuthFaultAsync(TlsBufferSession session, Stream transport)
        {
            byte[] scratch = ArrayPool<byte>.Shared.Rent(CipherBufSize);
            try
            {
                while (session.HasPendingOutput)
                {
                    session.DrainPendingOutput(scratch, out int n);
                    if (n > 0)
                    {
                        await transport.WriteAsync(scratch.AsMemory(0, n));
                        await transport.FlushAsync();
                    }
                }
            }
            catch
            {
                // Best-effort: the peer may have already torn down the connection.
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(scratch);
            }
        }

        // Like DriveHandshakeAsync but pauses on NeedsCertificateValidation to invoke the supplied
        // callback. The suspension is reported post-hoc: IsHandshakeComplete is already true on the
        // TLS state machine (TLS records have been exchanged), but Encrypt/Decrypt block until the
        // caller posts a verdict via SetRemoteCertificateValidationResult / AcceptWithDefaultValidation.
        private static async Task DriveHandshakeWithExternalValidationAsync(
            TlsBufferSession session, Stream transport, Action onSuspend)
        {
            byte[] netIn = ArrayPool<byte>.Shared.Rent(CipherBufSize);
            byte[] netOut = ArrayPool<byte>.Shared.Rent(CipherBufSize);
            int inUsed = 0;

            try
            {
                while (!session.IsHandshakeComplete)
                {
                    TlsOperationStatus status;
                    int consumed;
                    int produced;
                    try
                    {
                        status = session.Handshake(
                            netIn.AsSpan(0, inUsed),
                            netOut,
                            out consumed,
                            out produced);
                    }
                    catch (AuthenticationException)
                    {
                        // External validator rejected the peer certificate; the session is
                        // permanently faulted. Treat this as a terminal handshake state so the
                        // caller can assert on the resulting Encrypt/Decrypt behavior.
                        return;
                    }

                    if (consumed > 0)
                    {
                        if (consumed < inUsed)
                        {
                            Buffer.BlockCopy(netIn, consumed, netIn, 0, inUsed - consumed);
                        }
                        inUsed -= consumed;
                    }

                    if (produced > 0)
                    {
                        await transport.WriteAsync(netOut.AsMemory(0, produced));
                        await transport.FlushAsync();
                    }

                    switch (status)
                    {
                        case TlsOperationStatus.NeedsCertificateValidation:
                            onSuspend();
                            continue;

                        case TlsOperationStatus.Complete:
                            continue;

                        case TlsOperationStatus.DestinationTooSmall:
                            await DrainAsync(session, transport, netOut);
                            continue;

                        case TlsOperationStatus.NeedMoreData:
                            int r = await transport.ReadAsync(netIn.AsMemory(inUsed));
                            if (r == 0)
                            {
                                throw new IOException("Unexpected EOF during handshake.");
                            }
                            inUsed += r;
                            continue;

                        case TlsOperationStatus.Closed:
                            throw new IOException("Peer closed connection during handshake.");

                        default:
                            throw new InvalidOperationException($"Unexpected handshake status {status}.");
                    }
                }

                // Flush anything still pending (e.g. server-emitted NewSessionTickets in TLS 1.3
                // that arrived after the local handshake reached completion).
                while (session.HasPendingOutput)
                {
                    TlsOperationStatus drain = session.DrainPendingOutput(netOut, out int n);
                    if (n > 0)
                    {
                        await transport.WriteAsync(netOut.AsMemory(0, n));
                        await transport.FlushAsync();
                    }
                    if (drain != TlsOperationStatus.DestinationTooSmall)
                    {
                        break;
                    }
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(netIn);
                ArrayPool<byte>.Shared.Return(netOut);
            }
        }

        // ── Helpers ────────────────────────────────────────────────────────

        private static void StepHandshakeInMemory(
            TlsBufferSession session, byte[] input, ref int inputLen, byte[] output, ref int outputLen)
        {
            if (session.IsHandshakeComplete)
            {
                return;
            }

            TlsOperationStatus status = session.Handshake(
                input.AsSpan(0, inputLen),
                output.AsSpan(outputLen),
                out int consumed,
                out int produced);

            if (consumed > 0)
            {
                if (consumed < inputLen)
                {
                    Buffer.BlockCopy(input, consumed, input, 0, inputLen - consumed);
                }
                inputLen -= consumed;
            }
            outputLen += produced;

            while (session.HasPendingOutput)
            {
                session.DrainPendingOutput(output.AsSpan(outputLen), out int n);
                outputLen += n;
            }

            if (status == TlsOperationStatus.NeedsCertificateValidation)
            {
                // In-memory helper: defer to the default validation path (which honors
                // any RemoteCertificateValidationCallback on the underlying options).
                session.AcceptWithDefaultValidation();
            }

            Assert.NotEqual(TlsOperationStatus.Closed, status);
        }

        private static byte[] RoundtripRecord(TlsBufferSession sender, TlsBufferSession receiver, byte[] plaintext)
        {
            byte[] ct = new byte[CipherBufSize];
            int ctLen = 0;
            int sent = 0;
            while (sent < plaintext.Length)
            {
                sender.Write(
                    plaintext.AsSpan(sent),
                    ct.AsSpan(ctLen),
                    out int consumed,
                    out int produced);
                sent += consumed;
                ctLen += produced;
                while (sender.HasPendingOutput)
                {
                    sender.DrainPendingOutput(ct.AsSpan(ctLen), out int n);
                    ctLen += n;
                }
            }

            byte[] pt = new byte[CipherBufSize];
            int ptLen = 0;
            int ctOff = 0;
            while (ctOff < ctLen)
            {
                receiver.Read(
                    ct.AsSpan(ctOff, ctLen - ctOff),
                    pt.AsSpan(ptLen),
                    out int consumed,
                    out int produced);
                if (consumed == 0 && produced == 0)
                {
                    break;
                }
                ctOff += consumed;
                ptLen += produced;
            }
            return pt.AsSpan(0, ptLen).ToArray();
        }

        [Fact]
        public async Task ServerSession_ApplicationProtocols_NegotiatesAlpn()
        {
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
            using (clientStream)
            using (serverStream)
            using (SslStream clientSsl = new SslStream(clientStream, leaveInnerStreamOpen: false, TestHelper.AllowAnyServerCertificate))
            {
                using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions
                {
                    ServerCertificate = serverCert,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    ApplicationProtocols = new List<SslApplicationProtocol> { SslApplicationProtocol.Http2, SslApplicationProtocol.Http11 },
                });
                using TlsBufferSession session = NewBufferSession(ctx);

                Task clientHandshake = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = serverName,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
                    ApplicationProtocols = new List<SslApplicationProtocol> { SslApplicationProtocol.Http11, SslApplicationProtocol.Http2 },
                });
                Task serverHandshake = DriveHandshakeAsync(session, serverStream);
                await Task.WhenAll(clientHandshake, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));

                Assert.True(session.IsHandshakeComplete);
                Assert.Equal(SslApplicationProtocol.Http2, session.NegotiatedApplicationProtocol);
                Assert.Equal(SslApplicationProtocol.Http2, clientSsl.NegotiatedApplicationProtocol);
            }
        }

        [Fact]
        public async Task ServerSession_ServerCertificateSelectionCallback_InvokedWithSni()
        {
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            string? observedSni = null;
            int callbackCount = 0;

            (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
            using (clientStream)
            using (serverStream)
            using (SslStream clientSsl = new SslStream(clientStream, leaveInnerStreamOpen: false, TestHelper.AllowAnyServerCertificate))
            {
                using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions
                {
                    ServerCertificateSelectionCallback = (sender, hostName) =>
                    {
                        callbackCount++;
                        observedSni = hostName;
                        Assert.IsType<TlsSession>(sender, exactMatch: false);
                        return serverCert;
                    },
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                });
                using TlsBufferSession session = NewBufferSession(ctx);

                Task clientHandshake = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = serverName,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
                });
                Task serverHandshake = DriveHandshakeAsync(session, serverStream);
                await Task.WhenAll(clientHandshake, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));

                Assert.True(session.IsHandshakeComplete);
                Assert.Equal(1, callbackCount);
                Assert.Equal(serverName, observedSni);
            }
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.OSX, "SecureTransport does not support post-handshake renegotiation.")]
        public async Task ServerSession_RequestClientCertificate_Tls12_ProducesHandshakeBytes()
        {
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
            using (clientStream)
            using (serverStream)
            using (SslStream clientSsl = new SslStream(clientStream, leaveInnerStreamOpen: false, TestHelper.AllowAnyServerCertificate))
            {
                using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions
                {
                    ServerCertificate = serverCert,
                    EnabledSslProtocols = SslProtocols.Tls12,
                    AllowRenegotiation = true,
                });
                using TlsBufferSession session = NewBufferSession(ctx);

                Task clientHandshake = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = serverName,
                    EnabledSslProtocols = SslProtocols.Tls12,
                    RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
                    AllowRenegotiation = true,
                });
                Task serverHandshake = DriveHandshakeAsync(session, serverStream);
                await Task.WhenAll(clientHandshake, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));

                Assert.True(session.IsHandshakeComplete);
                Assert.Equal(SslProtocols.Tls12, session.NegotiatedProtocol);

                // On TLS 1.2, post-handshake client-cert request is implemented
                // as a renegotiation initiated by a HelloRequest. We only verify
                // that the API runs and emits handshake bytes; driving the
                // exchange back through SslStream is out of scope because the
                // standalone TlsSession leaves the post-handshake read loop to
                // the caller.
                byte[] reneg = ArrayPool<byte>.Shared.Rent(CipherBufSize);
                try
                {
                    TlsOperationStatus status = session.RequestClientCertificate(reneg, out int produced);
                    Assert.NotEqual(TlsOperationStatus.Closed, status);
                    Assert.True(produced > 0, "RequestClientCertificate should emit a HelloRequest.");
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(reneg);
                }
            }
        }

        // Drives the post-handshake client-certificate exchange all the way to completion
        // against a real SslStream peer, rather than only asserting that the initial
        // HelloRequest/CertificateRequest bytes are produced. The session is created with
        // client certificates optional; after the initial handshake the server calls
        // RequestClientCertificate and drives the second handshake through Handshake() just
        // like the initial one -- it re-surfaces NeedsCertificateValidation (re-running the
        // validation callback) and settles by returning Complete, at which point the
        // presented client certificate becomes observable. This exercises the same server
        // paths SslStream.NegotiateClientCertificateAsync exercises.
        [Theory]
        [InlineData(SslProtocols.Tls12)]
        [InlineData(SslProtocols.Tls13)]
        [SkipOnPlatform(TestPlatforms.OSX, "SecureTransport does not support post-handshake client authentication.")]
        public async Task ServerSession_RequestClientCertificate_DrivesSecondHandshakeToCompletion(SslProtocols protocol)
        {
            if (protocol == SslProtocols.Tls13 && !PlatformDetection.SupportsTls13)
            {
                // Skip TLS 1.3 rows on platforms where TLS 1.3 is unavailable.
                return;
            }

            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            using X509Certificate2 clientCert = TestCertificates.GetClientCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            int validatorCalls = 0;
            string? observedInCallbackThumbprint = null;

            (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
            using (clientStream)
            using (serverStream)
            using (SslStream clientSsl = new SslStream(clientStream, leaveInnerStreamOpen: false, TestHelper.AllowAnyServerCertificate))
            {
                // Client certificate is optional for the initial handshake; the server only
                // demands it later via RequestClientCertificate.
                using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions
                {
                    ServerCertificate = serverCert,
                    EnabledSslProtocols = protocol,
                    ClientCertificateRequired = false,
                    AllowRenegotiation = true,
                    RemoteCertificateValidationCallback = (_, cert, _, _) =>
                    {
                        Interlocked.Increment(ref validatorCalls);
                        observedInCallbackThumbprint = (cert as X509Certificate2)?.Thumbprint;
                        return true;
                    },
                });
                using TlsBufferSession session = NewBufferSession(ctx);

                Task clientAuth = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = serverName,
                    EnabledSslProtocols = protocol,
                    AllowRenegotiation = true,
                    ClientCertificates = new X509CertificateCollection { clientCert },
                    RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
                });
                Task serverHandshake = DriveHandshakeAsync(session, serverStream);
                await Task.WhenAll(clientAuth, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));

                Assert.True(session.IsHandshakeComplete);
                // No client certificate was requested during the initial handshake.
                Assert.Null(session.GetRemoteCertificate());

                // The initial server handshake ran the validation callback once for the
                // (absent) client certificate. Reset so the assertions below measure only the
                // post-handshake negotiation.
                validatorCalls = 0;
                observedInCallbackThumbprint = null;

                // The peer must be reading for the post-handshake exchange to progress.
                byte[] appBuf = new byte[TestHelper.s_ping.Length];
                Task<int> clientRead = clientSsl.ReadAsync(appBuf).AsTask();

                await DriveClientCertNegotiationAsync(session, serverStream).WaitAsync(TimeSpan.FromSeconds(30));

                // Do not dispose: GetRemoteCertificate can hand back an instance the session still
                // references, so the test must not dispose it (clone it if it must outlive the session).
                X509Certificate2? negotiated = session.GetRemoteCertificate();
                Assert.NotNull(negotiated);
                Assert.Equal(clientCert.Thumbprint, negotiated!.Thumbprint);
                Assert.Equal(1, validatorCalls);
                Assert.Equal(clientCert.Thumbprint, observedInCallbackThumbprint);

                // Unblock the client's read to prove the session is still usable afterwards.
                await WritePlaintextAsync(session, serverStream, TestHelper.s_ping).WaitAsync(TimeSpan.FromSeconds(30));
                Assert.Equal(TestHelper.s_ping.Length, await clientRead.WaitAsync(TimeSpan.FromSeconds(30)));
                Assert.Equal(TestHelper.s_ping, appBuf);
            }
        }

        // After a post-handshake client-certificate negotiation the session must remain a
        // fully usable secure channel in both directions.
        [Theory]
        [InlineData(SslProtocols.Tls12)]
        [InlineData(SslProtocols.Tls13)]
        [SkipOnPlatform(TestPlatforms.OSX, "SecureTransport does not support post-handshake client authentication.")]
        public async Task ServerSession_RequestClientCertificate_SessionRemainsUsable(SslProtocols protocol)
        {
            if (protocol == SslProtocols.Tls13 && !PlatformDetection.SupportsTls13)
            {
                // Skip TLS 1.3 rows on platforms where TLS 1.3 is unavailable.
                return;
            }

            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            using X509Certificate2 clientCert = TestCertificates.GetClientCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
            using (clientStream)
            using (serverStream)
            using (SslStream clientSsl = new SslStream(clientStream, leaveInnerStreamOpen: false, TestHelper.AllowAnyServerCertificate))
            {
                using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions
                {
                    ServerCertificate = serverCert,
                    EnabledSslProtocols = protocol,
                    ClientCertificateRequired = false,
                    AllowRenegotiation = true,
                    RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
                });
                using TlsBufferSession session = NewBufferSession(ctx);

                Task clientAuth = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = serverName,
                    EnabledSslProtocols = protocol,
                    AllowRenegotiation = true,
                    ClientCertificates = new X509CertificateCollection { clientCert },
                    RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
                });
                Task serverHandshake = DriveHandshakeAsync(session, serverStream);
                await Task.WhenAll(clientAuth, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));

                // Client stays parked in a read so the post-handshake exchange can drive.
                byte[] pingBuf = new byte[TestHelper.s_ping.Length];
                Task<int> clientRead = clientSsl.ReadAsync(pingBuf).AsTask();

                await DriveClientCertNegotiationAsync(session, serverStream).WaitAsync(TimeSpan.FromSeconds(30));

                // Do not dispose: GetRemoteCertificate can hand back an instance the session still
                // references, so the test must not dispose it (clone it if it must outlive the session).
                X509Certificate2? negotiated = session.GetRemoteCertificate();
                Assert.NotNull(negotiated);
                Assert.Equal(clientCert.Thumbprint, negotiated!.Thumbprint);

                // Server -> client application record unblocks the parked read.
                await WritePlaintextAsync(session, serverStream, TestHelper.s_ping).WaitAsync(TimeSpan.FromSeconds(30));
                Assert.Equal(TestHelper.s_ping.Length, await clientRead.WaitAsync(TimeSpan.FromSeconds(30)));
                Assert.Equal(TestHelper.s_ping, pingBuf);

                // Client -> server application record round-trips through the same session.
                Task clientWrite = clientSsl.WriteAsync(TestHelper.s_pong).AsTask();
                byte[] serverGot = await ReadOnePlaintextRecordAsync(session, serverStream, TestHelper.s_pong.Length)
                    .WaitAsync(TimeSpan.FromSeconds(30));
                await clientWrite.WaitAsync(TimeSpan.FromSeconds(30));
                Assert.Equal(TestHelper.s_pong, serverGot);
            }
        }

        // Once RequestClientCertificate re-arms the handshake state machine, the session is no
        // longer in a completed state, so application-data Read/Write must be rejected until the
        // second handshake is driven to completion -- exactly as they are before the initial
        // handshake completes. Driving to completion then restores normal operation.
        [Theory]
        [InlineData(SslProtocols.Tls12)]
        [InlineData(SslProtocols.Tls13)]
        [SkipOnPlatform(TestPlatforms.OSX, "SecureTransport does not support post-handshake client authentication.")]
        public async Task ServerSession_RequestClientCertificate_ReadWriteDuringSecondHandshake_Throws(SslProtocols protocol)
        {
            if (protocol == SslProtocols.Tls13 && !PlatformDetection.SupportsTls13)
            {
                // Skip TLS 1.3 rows on platforms where TLS 1.3 is unavailable.
                return;
            }

            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            using X509Certificate2 clientCert = TestCertificates.GetClientCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
            using (clientStream)
            using (serverStream)
            using (SslStream clientSsl = new SslStream(clientStream, leaveInnerStreamOpen: false, TestHelper.AllowAnyServerCertificate))
            {
                using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions
                {
                    ServerCertificate = serverCert,
                    EnabledSslProtocols = protocol,
                    ClientCertificateRequired = false,
                    AllowRenegotiation = true,
                    RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
                });
                using TlsBufferSession session = NewBufferSession(ctx);

                Task clientAuth = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = serverName,
                    EnabledSslProtocols = protocol,
                    AllowRenegotiation = true,
                    ClientCertificates = new X509CertificateCollection { clientCert },
                    RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
                });
                Task serverHandshake = DriveHandshakeAsync(session, serverStream);
                await Task.WhenAll(clientAuth, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));
                Assert.True(session.IsHandshakeComplete);

                // Client stays parked in a read so the post-handshake exchange can later drive.
                byte[] pingBuf = new byte[TestHelper.s_ping.Length];
                Task<int> clientRead = clientSsl.ReadAsync(pingBuf).AsTask();

                // Stage the post-handshake CertificateRequest and flush it. This re-arms the
                // handshake state machine (IsHandshakeComplete flips back to false). The staged
                // CertificateRequest flight may not fit the destination in a single call, so drain
                // until the status is no longer DestinationTooSmall before asserting completion.
                byte[] netOut = new byte[CipherBufSize];
                TlsOperationStatus reqStatus;
                do
                {
                    reqStatus = session.RequestClientCertificate(netOut, out int produced);
                    Assert.NotEqual(TlsOperationStatus.Closed, reqStatus);
                    if (produced > 0)
                    {
                        await serverStream.WriteAsync(netOut.AsMemory(0, produced)).AsTask().WaitAsync(TimeSpan.FromSeconds(30));
                        await serverStream.FlushAsync().WaitAsync(TimeSpan.FromSeconds(30));
                    }
                }
                while (reqStatus == TlsOperationStatus.DestinationTooSmall);
                Assert.Equal(TlsOperationStatus.Complete, reqStatus);
                Assert.False(session.IsHandshakeComplete);

                // While the second handshake is in progress, application Read/Write are rejected.
                byte[] scratch = new byte[CipherBufSize];
                Assert.Throws<InvalidOperationException>(() =>
                    session.Write(TestHelper.s_ping, scratch, out _, out _));
                Assert.Throws<InvalidOperationException>(() =>
                    session.Read(ReadOnlySpan<byte>.Empty, scratch, out _, out _));

                // Driving the second handshake to completion restores a usable secure channel.
                await DriveHandshakeAsync(session, serverStream).WaitAsync(TimeSpan.FromSeconds(30));
                Assert.True(session.IsHandshakeComplete);
                X509Certificate2? negotiated = session.GetRemoteCertificate();
                Assert.NotNull(negotiated);
                Assert.Equal(clientCert.Thumbprint, negotiated!.Thumbprint);

                // Application data flows again now that the handshake has completed.
                await WritePlaintextAsync(session, serverStream, TestHelper.s_ping).WaitAsync(TimeSpan.FromSeconds(30));
                Assert.Equal(TestHelper.s_ping.Length, await clientRead.WaitAsync(TimeSpan.FromSeconds(30)));
                Assert.Equal(TestHelper.s_ping, pingBuf);
            }
        }

        // A TLS 1.3 client that sets no certificate doesn't offer post-handshake authentication,
        // so RequestClientCertificate on a buffered server has nothing to request: it writes no
        // bytes, completes without re-arming the handshake, and the session stays usable in both
        // directions. Buffered analog of SocketBoundSession_RequestClientCertificate_Tls13PhaNotOffered_Completes.
        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.SupportsTls13))]
        [PlatformSpecific(TestPlatforms.Linux)]
        public async Task ServerSession_RequestClientCertificate_Tls13PhaNotOffered_Completes()
        {
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
            using (clientStream)
            using (serverStream)
            using (SslStream clientSsl = new SslStream(clientStream, leaveInnerStreamOpen: false, TestHelper.AllowAnyServerCertificate))
            {
                using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions
                {
                    ServerCertificate = serverCert,
                    EnabledSslProtocols = SslProtocols.Tls13,
                    ClientCertificateRequired = false,
                });
                using TlsBufferSession session = NewBufferSession(ctx);

                Task clientAuth = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = serverName,
                    EnabledSslProtocols = SslProtocols.Tls13,
                    RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
                });
                Task serverHandshake = DriveHandshakeAsync(session, serverStream);
                await Task.WhenAll(clientAuth, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));

                byte[] pingBuf = new byte[TestHelper.s_ping.Length];
                Task<int> clientRead = clientSsl.ReadAsync(pingBuf).AsTask();

                byte[] request = new byte[CipherBufSize];
                Assert.Equal(TlsOperationStatus.Complete, session.RequestClientCertificate(request, out int written));
                Assert.Equal(0, written);
                Assert.True(session.IsHandshakeComplete);
                Assert.Null(session.GetRemoteCertificate());

                await WritePlaintextAsync(session, serverStream, TestHelper.s_ping).WaitAsync(TimeSpan.FromSeconds(30));
                Assert.Equal(TestHelper.s_ping.Length, await clientRead.WaitAsync(TimeSpan.FromSeconds(30)));
                Assert.Equal(TestHelper.s_ping, pingBuf);

                Task clientWrite = clientSsl.WriteAsync(TestHelper.s_pong).AsTask();
                byte[] serverGot = await ReadOnePlaintextRecordAsync(session, serverStream, TestHelper.s_pong.Length)
                    .WaitAsync(TimeSpan.FromSeconds(30));
                await clientWrite.WaitAsync(TimeSpan.FromSeconds(30));
                Assert.Equal(TestHelper.s_pong, serverGot);
            }
        }

        // Server-side counterpart to SslStream.NegotiateClientCertificateAsync for a standalone
        // TlsBufferSession. Stages the post-handshake client-certificate request and flushes it,
        // then drives the second handshake to completion through Handshake() exactly like the
        // initial handshake (surfacing NeedsCertificateValidation, then Complete). The peer
        // SslStream must be blocked in a Read for its side of the exchange to make progress.
        private static async Task DriveClientCertNegotiationAsync(TlsBufferSession session, Stream transport)
        {
            byte[] netOut = ArrayPool<byte>.Shared.Rent(CipherBufSize);
            try
            {
                // Stage the post-handshake client-certificate request and flush it to the peer.
                // While the staged request does not fit the destination the call re-enters to
                // drain the remainder without re-initiating the negotiation.
                TlsOperationStatus reqStatus;
                do
                {
                    reqStatus = session.RequestClientCertificate(netOut, out int produced);
                    Assert.NotEqual(TlsOperationStatus.Closed, reqStatus);
                    if (produced > 0)
                    {
                        await transport.WriteAsync(netOut.AsMemory(0, produced));
                        await transport.FlushAsync();
                    }
                }
                while (reqStatus == TlsOperationStatus.DestinationTooSmall);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(netOut);
            }

            // Drive the second handshake to completion through Handshake() exactly like the
            // initial handshake (surfacing NeedsCertificateValidation, then Complete).
            await DriveHandshakeAsync(session, transport);
        }

        private static Task DriveHandshakeAsync(TlsBufferSession session, Stream transport)
            => DriveHandshakeAsync(session, transport, serverContextFactory: null);

        private static async Task DriveHandshakeAsync(
            TlsBufferSession session,
            Stream transport,
            Func<SslClientHelloInfo, TlsContext>? serverContextFactory)
        {
            byte[] netIn = ArrayPool<byte>.Shared.Rent(CipherBufSize);
            byte[] netOut = ArrayPool<byte>.Shared.Rent(CipherBufSize);
            int inUsed = 0;

            try
            {
                while (!session.IsHandshakeComplete)
                {
                    TlsOperationStatus status = session.Handshake(
                        netIn.AsSpan(0, inUsed),
                        netOut,
                        out int consumed,
                        out int produced);

                    if (consumed > 0)
                    {
                        if (consumed < inUsed)
                        {
                            Buffer.BlockCopy(netIn, consumed, netIn, 0, inUsed - consumed);
                        }
                        inUsed -= consumed;
                    }

                    if (produced > 0)
                    {
                        await transport.WriteAsync(netOut.AsMemory(0, produced));
                        await transport.FlushAsync();
                    }

                    switch (status)
                    {
                        case TlsOperationStatus.Complete:
                            continue;

                        case TlsOperationStatus.NeedsTlsContext:
                            if (serverContextFactory is null)
                            {
                                throw new InvalidOperationException(
                                    "Handshake suspended on NeedsServerOptions but no factory was supplied.");
                            }
                            session.SetContext(serverContextFactory(session.ClientHelloInfo!.Value));
                            continue;

                        case TlsOperationStatus.NeedsCertificateValidation:
                            session.AcceptWithDefaultValidation();
                            continue;

                        case TlsOperationStatus.DestinationTooSmall:
                            await DrainAsync(session, transport, netOut);
                            continue;

                        case TlsOperationStatus.NeedMoreData:
                            int r = await transport.ReadAsync(netIn.AsMemory(inUsed));
                            if (r == 0)
                            {
                                throw new IOException("Unexpected EOF during handshake.");
                            }
                            inUsed += r;
                            continue;

                        case TlsOperationStatus.Closed:
                            throw new IOException("Peer closed connection during handshake.");
                    }
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(netIn);
                ArrayPool<byte>.Shared.Return(netOut);
            }
        }

        private static async Task<byte[]> ReadOnePlaintextRecordAsync(
            TlsBufferSession session, Stream transport, int expectedLength)
        {
            byte[] netIn = ArrayPool<byte>.Shared.Rent(CipherBufSize);
            byte[] plain = ArrayPool<byte>.Shared.Rent(CipherBufSize);
            int inUsed = 0;

            try
            {
                while (true)
                {
                    TlsOperationStatus status = session.Read(
                        netIn.AsSpan(0, inUsed),
                        plain,
                        out int consumed,
                        out int produced);

                    if (consumed > 0)
                    {
                        if (consumed < inUsed)
                        {
                            Buffer.BlockCopy(netIn, consumed, netIn, 0, inUsed - consumed);
                        }
                        inUsed -= consumed;
                    }

                    if (produced > 0)
                    {
                        Assert.Equal(expectedLength, produced);
                        byte[] result = plain.AsSpan(0, produced).ToArray();
                        return result;
                    }

                    switch (status)
                    {
                        case TlsOperationStatus.Complete:
                            continue;

                        case TlsOperationStatus.NeedMoreData:
                            int r = await transport.ReadAsync(netIn.AsMemory(inUsed));
                            if (r == 0)
                            {
                                throw new IOException("Unexpected EOF while reading plaintext.");
                            }
                            inUsed += r;
                            continue;

                        case TlsOperationStatus.DestinationTooSmall:
                            byte[] outBuf = ArrayPool<byte>.Shared.Rent(CipherBufSize);
                            try { await DrainAsync(session, transport, outBuf); }
                            finally { ArrayPool<byte>.Shared.Return(outBuf); }
                            continue;

                        case TlsOperationStatus.Closed:
                            throw new IOException("Connection closed while reading plaintext.");
                    }
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(netIn);
                ArrayPool<byte>.Shared.Return(plain);
            }
        }

        private static async Task WritePlaintextAsync(TlsBufferSession session, Stream transport, ReadOnlyMemory<byte> data)
        {
            byte[] outBuf = ArrayPool<byte>.Shared.Rent(CipherBufSize);
            try
            {
                int sent = 0;
                while (sent < data.Length)
                {
                    TlsOperationStatus status = session.Write(
                        data.Span[sent..],
                        outBuf,
                        out int consumed,
                        out int produced);

                    sent += consumed;

                    if (produced > 0)
                    {
                        await transport.WriteAsync(outBuf.AsMemory(0, produced));
                        await transport.FlushAsync();
                    }

                    if (status == TlsOperationStatus.DestinationTooSmall)
                    {
                        await DrainAsync(session, transport, outBuf);
                    }
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(outBuf);
            }
        }

        private static async Task DrainAsync(TlsBufferSession session, Stream transport, byte[] scratch)
        {
            while (session.HasPendingOutput)
            {
                TlsOperationStatus s = session.DrainPendingOutput(scratch, out int n);
                if (n > 0)
                {
                    await transport.WriteAsync(scratch.AsMemory(0, n));
                    await transport.FlushAsync();
                }
                if (s != TlsOperationStatus.DestinationTooSmall)
                {
                    break;
                }
            }
        }

        [Fact]
        public async Task SocketBoundSession_HandshakeAndPingPong_Succeeds()
        {
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            using Socket listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            listener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            listener.Listen(1);
            int port = ((IPEndPoint)listener.LocalEndPoint!).Port;

            using Socket clientUnderlying = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            Task connect = clientUnderlying.ConnectAsync(IPAddress.Loopback, port);
            using Socket serverSocket = await listener.AcceptAsync();
            await connect;

            // Configure as non-blocking; TlsSession contract requires it.
            serverSocket.Blocking = false;

            // Hand the raw handle to TlsSession; it takes ownership.
            SafeSocketHandle serverHandle = serverSocket.SafeHandle;

            using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions
            {
                ServerCertificate = serverCert,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                ClientCertificateRequired = false,
            });
            using TlsSocketSession session = NewSocketSession(ctx, serverHandle);
            Assert.Same(serverHandle, session.Socket);

            using SslStream clientSsl = new SslStream(new NetworkStream(clientUnderlying, ownsSocket: false), leaveInnerStreamOpen: false, TestHelper.AllowAnyServerCertificate);
            Task clientHandshake = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = serverName,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
            });

            Task serverHandshake = Task.Run(async () =>
            {
                while (true)
                {
                    TlsOperationStatus s = session.Handshake();
                    if (s == TlsOperationStatus.Complete)
                    {
                        return;
                    }
                    if (s == TlsOperationStatus.NeedsCertificateValidation)
                    {
                        session.AcceptWithDefaultValidation();
                        continue;
                    }
                    if (s == TlsOperationStatus.NeedMoreData || s == TlsOperationStatus.DestinationTooSmall)
                    {
                        // Simple poll-based scheduler; tests run on loopback so this is cheap.
                        await Task.Delay(5);
                        continue;
                    }
                    throw new InvalidOperationException($"Unexpected handshake status: {s}");
                }
            });

            await Task.WhenAll(clientHandshake, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));
            Assert.True(session.IsHandshakeComplete);

            // Client → server ping
            byte[] ping = "PING"u8.ToArray();
            Task clientWrite = clientSsl.WriteAsync(ping).AsTask();
            byte[] received = new byte[ping.Length];
            int got = 0;
            while (got < received.Length)
            {
                TlsOperationStatus rs = session.Read(received.AsSpan(got), out int n);
                if (n > 0)
                {
                    got += n;
                    continue;
                }
                if (rs == TlsOperationStatus.NeedMoreData)
                {
                    await Task.Delay(5);
                    continue;
                }
                Assert.Fail($"Unexpected read status: {rs}");
            }
            await clientWrite;
            Assert.Equal(ping, received);

            // Server → client pong
            byte[] pong = "PONG"u8.ToArray();
            int sent = 0;
            while (sent < pong.Length)
            {
                TlsOperationStatus ws = session.Write(pong.AsSpan(sent), out int n);
                sent += n;
                if (ws == TlsOperationStatus.Complete)
                {
                    continue;
                }
                if (ws == TlsOperationStatus.DestinationTooSmall)
                {
                    await Task.Delay(5);
                    continue;
                }
                Assert.Fail($"Unexpected write status: {ws}");
            }

            byte[] back = new byte[pong.Length];
            int r = 0;
            while (r < back.Length)
            {
                int n = await clientSsl.ReadAsync(back.AsMemory(r));
                Assert.True(n > 0);
                r += n;
            }
            Assert.Equal(pong, back);

            // Cleanup: session owns serverHandle and will close it on dispose.
        }

        // Socket analog of TlsSession_OperationsBeforeHandshake_Throw: Read/Write on a
        // socket-bound session before the handshake completes must throw
        // InvalidOperationException. The peer socket is left as a plain (non-TLS) connected
        // socket because the handshake is never driven.
        [Fact]
        public async Task SocketBoundSession_OperationsBeforeHandshake_Throw()
        {
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();

            using Socket listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            listener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            listener.Listen(1);
            int port = ((IPEndPoint)listener.LocalEndPoint!).Port;

            using Socket clientUnderlying = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            Task connect = clientUnderlying.ConnectAsync(IPAddress.Loopback, port);
            using Socket serverSocket = await listener.AcceptAsync();
            await connect;

            serverSocket.Blocking = false;
            SafeSocketHandle serverHandle = serverSocket.SafeHandle;

            using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions
            {
                ServerCertificate = serverCert,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                ClientCertificateRequired = false,
            });
            using TlsSocketSession session = NewSocketSession(ctx, serverHandle);

            Assert.False(session.IsHandshakeComplete);

            byte[] buf = new byte[16];
            Assert.Throws<InvalidOperationException>(() => session.Write(buf, out _));
            Assert.Throws<InvalidOperationException>(() => session.Read(buf, out _));
        }

        // Socket analog of ServerSession_Shutdown_DeliversCloseNotifyToSslStreamClient: after a
        // successful socket-bound handshake, Shutdown() must send a close_notify over the socket
        // that the SslStream peer observes as a clean EOF on its next read.
        [Fact]
        public async Task SocketBoundServerSession_Shutdown_DeliversCloseNotifyToSslStreamClient()
        {
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            using Socket listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            listener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            listener.Listen(1);
            int port = ((IPEndPoint)listener.LocalEndPoint!).Port;

            using Socket clientUnderlying = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            Task connect = clientUnderlying.ConnectAsync(IPAddress.Loopback, port);
            using Socket serverSocket = await listener.AcceptAsync();
            await connect;

            serverSocket.Blocking = false;
            SafeSocketHandle serverHandle = serverSocket.SafeHandle;

            using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions
            {
                ServerCertificate = serverCert,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                ClientCertificateRequired = false,
            });
            using TlsSocketSession session = NewSocketSession(ctx, serverHandle);

            using SslStream clientSsl = new SslStream(new NetworkStream(clientUnderlying, ownsSocket: false), leaveInnerStreamOpen: false, TestHelper.AllowAnyServerCertificate);
            Task clientHandshake = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = serverName,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
            });

            Task serverHandshake = Task.Run(() => DriveSocketHandshakeToCompletionAsync(session));
            await Task.WhenAll(clientHandshake, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));
            Assert.True(session.IsHandshakeComplete);

            TlsOperationStatus status;
            long shutdownDeadline = Environment.TickCount64 + 30_000;
            while (true)
            {
                status = session.Shutdown();
                if (status == TlsOperationStatus.DestinationTooSmall)
                {
                    Assert.True(Environment.TickCount64 < shutdownDeadline, "Shutdown() kept returning DestinationTooSmall and did not complete within the timeout.");
                    await Task.Delay(5);
                    continue;
                }
                break;
            }
            Assert.Equal(TlsOperationStatus.Closed, status);

            // Client should observe EOF (close_notify) on the next read.
            byte[] buf = new byte[16];
            int n = await clientSsl.ReadAsync(buf).AsTask().WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Equal(0, n);
        }

        // Socket analog of ServerSession_MutualAuth_InitialHandshake_InvokesValidator: a
        // socket-bound server session that requires a client certificate must surface
        // NeedsCertificateValidation from Handshake() (proving suspension is reachable on the
        // socket path) and, once resolved via AcceptWithDefaultValidation, must invoke the
        // user RemoteCertificateValidationCallback exactly once with the presented client cert.
        [Theory]
        [InlineData(SslProtocols.Tls12)]
        [InlineData(SslProtocols.Tls13)]
        public async Task SocketBoundSession_MutualAuth_InitialHandshake_SurfacesSuspensionAndInvokesValidator(SslProtocols protocol)
        {
            if (protocol == SslProtocols.Tls13 && !PlatformDetection.SupportsTls13)
            {
                return;
            }

            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            using X509Certificate2 clientCert = TestCertificates.GetClientCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            int validatorCalls = 0;
            string? observedInCallbackThumbprint = null;
            bool suspensionObserved = false;

            using Socket listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            listener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            listener.Listen(1);
            int port = ((IPEndPoint)listener.LocalEndPoint!).Port;

            using Socket clientUnderlying = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            Task connect = clientUnderlying.ConnectAsync(IPAddress.Loopback, port);
            using Socket serverSocket = await listener.AcceptAsync();
            await connect;

            serverSocket.Blocking = false;
            SafeSocketHandle serverHandle = serverSocket.SafeHandle;

            using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions
            {
                ServerCertificate = serverCert,
                EnabledSslProtocols = protocol,
                ClientCertificateRequired = true,
                RemoteCertificateValidationCallback = (_, cert, _, _) =>
                {
                    Interlocked.Increment(ref validatorCalls);
                    observedInCallbackThumbprint = (cert as X509Certificate2)?.Thumbprint;
                    return true;
                },
            });
            using TlsSocketSession session = NewSocketSession(ctx, serverHandle);

            using SslStream clientSsl = new SslStream(new NetworkStream(clientUnderlying, ownsSocket: false), leaveInnerStreamOpen: false, TestHelper.AllowAnyServerCertificate);
            Task clientAuth = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = serverName,
                EnabledSslProtocols = protocol,
                ClientCertificates = new X509CertificateCollection { clientCert },
                RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
            });

            Task serverHandshake = Task.Run(() => DriveSocketHandshakeToCompletionAsync(session, onSuspend: () => suspensionObserved = true));
            await Task.WhenAll(clientAuth, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));

            Assert.True(session.IsHandshakeComplete);
            Assert.True(suspensionObserved, "Server never observed NeedsCertificateValidation on the socket path.");
            Assert.Equal(1, validatorCalls);
            Assert.Equal(clientCert.Thumbprint, observedInCallbackThumbprint);

            using X509Certificate2? remote = session.GetRemoteCertificate();
            Assert.NotNull(remote);
            Assert.Equal(clientCert.Thumbprint, remote!.Thumbprint);
        }

        // Socket analog of ServerSession_RequestClientCertificate_DrivesSecondHandshakeToCompletion:
        // RequestClientCertificate() on a socket-bound server stages the post-handshake
        // CertificateRequest over the socket, and driving Handshake() to completion re-surfaces
        // NeedsCertificateValidation, invokes the validator once for the presented client cert,
        // and leaves the session usable for application data. Also asserts that application
        // Read/Write are rejected with InvalidOperationException while the second handshake is in
        // progress (the socket analog of the buffered ReadWriteDuringSecondHandshake_Throws case).
        [Theory]
        [InlineData(SslProtocols.Tls12, true)]
        [InlineData(SslProtocols.Tls12, false)]
        [InlineData(SslProtocols.Tls13, true)]
        [InlineData(SslProtocols.Tls13, false)]
        [SkipOnPlatform(TestPlatforms.OSX, "SecureTransport does not support post-handshake client authentication.")]
        public async Task SocketBoundSession_RequestClientCertificate_DrivesSecondHandshakeToCompletion(SslProtocols protocol, bool startClientReadBeforeRequest)
        {
            if (protocol == SslProtocols.Tls13 && !PlatformDetection.SupportsTls13)
            {
                return;
            }

            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            using X509Certificate2 clientCert = TestCertificates.GetClientCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            int validatorCalls = 0;
            string? observedInCallbackThumbprint = null;
            bool suspensionObserved = false;

            using Socket listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            listener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            listener.Listen(1);
            int port = ((IPEndPoint)listener.LocalEndPoint!).Port;

            using Socket clientUnderlying = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            Task connect = clientUnderlying.ConnectAsync(IPAddress.Loopback, port);
            using Socket serverSocket = await listener.AcceptAsync();
            await connect;

            serverSocket.Blocking = false;
            SafeSocketHandle serverHandle = serverSocket.SafeHandle;

            using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions
            {
                ServerCertificate = serverCert,
                EnabledSslProtocols = protocol,
                ClientCertificateRequired = false,
                AllowRenegotiation = true,
                RemoteCertificateValidationCallback = (_, cert, _, _) =>
                {
                    Interlocked.Increment(ref validatorCalls);
                    observedInCallbackThumbprint = (cert as X509Certificate2)?.Thumbprint;
                    return true;
                },
            });
            using TlsSocketSession session = NewSocketSession(ctx, serverHandle);

            using SslStream clientSsl = new SslStream(new NetworkStream(clientUnderlying, ownsSocket: false), leaveInnerStreamOpen: false, TestHelper.AllowAnyServerCertificate);
            Task clientAuth = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = serverName,
                EnabledSslProtocols = protocol,
                AllowRenegotiation = true,
                ClientCertificates = new X509CertificateCollection { clientCert },
                RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
            });

            Task serverHandshake = Task.Run(() => DriveSocketHandshakeToCompletionAsync(session));
            await Task.WhenAll(clientAuth, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));

            Assert.True(session.IsHandshakeComplete);
            Assert.Null(session.GetRemoteCertificate());

            // Measure only the post-handshake negotiation.
            Interlocked.Exchange(ref validatorCalls, 0);
            observedInCallbackThumbprint = null;

            // The peer must be reading for the post-handshake exchange to progress.
            byte[] appBuf = new byte[TestHelper.s_ping.Length];
            Task<int>? clientRead = startClientReadBeforeRequest ? clientSsl.ReadAsync(appBuf).AsTask() : null;

            await Task.Run(async () =>
            {
                StageClientCertRequestOverSocket(session);

                // Application Read/Write are rejected while the second handshake is in progress.
                Assert.False(session.IsHandshakeComplete);
                Assert.Throws<InvalidOperationException>(() => session.Write(TestHelper.s_ping, out _));
                Assert.Throws<InvalidOperationException>(() => session.Read(new byte[TestHelper.s_ping.Length], out _));

                if (!startClientReadBeforeRequest)
                {
                    Assert.Equal(TlsOperationStatus.NeedMoreData, session.Handshake());
                    clientRead = clientSsl.ReadAsync(appBuf).AsTask();
                }

                await DriveSocketHandshakeToCompletionAsync(session, onSuspend: () =>
                {
                    suspensionObserved = true;

                    // The second handshake has completed on the wire but its certificate
                    // validation is still pending, so every top-level session operation --
                    // including another RequestClientCertificate -- must be rejected until the
                    // caller records the result. This mirrors the Read/Write guard above and
                    // covers the RequestClientCertificate external-validation gate on both the
                    // OpenSSL fd fast path and the SChannel buffered-over-socket path.
                    Assert.Throws<InvalidOperationException>(() => session.RequestClientCertificate());
                    Assert.Throws<InvalidOperationException>(() => session.Write(TestHelper.s_ping, out _));
                    Assert.Throws<InvalidOperationException>(() => session.Read(new byte[TestHelper.s_ping.Length], out _));
                });
            }).WaitAsync(TimeSpan.FromSeconds(30));

            Assert.True(suspensionObserved, "Server never observed NeedsCertificateValidation during the post-handshake exchange.");

            // Do not dispose: GetRemoteCertificate can hand back an instance the session still
            // references, so the test must not dispose it (clone it if it must outlive the session).
            X509Certificate2? negotiated = session.GetRemoteCertificate();
            Assert.NotNull(negotiated);
            Assert.Equal(clientCert.Thumbprint, negotiated!.Thumbprint);
            Assert.Equal(1, validatorCalls);
            Assert.Equal(clientCert.Thumbprint, observedInCallbackThumbprint);

            // Prove the session is still usable: unblock the client's parked read.
            await WriteAllOverSocketAsync(session, TestHelper.s_ping).WaitAsync(TimeSpan.FromSeconds(30));
            Assert.NotNull(clientRead);
            Assert.Equal(TestHelper.s_ping.Length, await clientRead.WaitAsync(TimeSpan.FromSeconds(30)));
            Assert.Equal(TestHelper.s_ping, appBuf);
        }

        // A TLS 1.3 client that sets no certificate doesn't offer post-handshake authentication,
        // so RequestClientCertificate() on a socket-bound server has nothing to request: it
        // completes without re-arming the handshake and the session stays usable.
        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.SupportsTls13))]
        [PlatformSpecific(TestPlatforms.Linux)]
        public async Task SocketBoundSession_RequestClientCertificate_Tls13PhaNotOffered_Completes()
        {
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            using Socket listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            listener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            listener.Listen(1);
            int port = ((IPEndPoint)listener.LocalEndPoint!).Port;

            using Socket clientUnderlying = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            Task connect = clientUnderlying.ConnectAsync(IPAddress.Loopback, port);
            using Socket serverSocket = await listener.AcceptAsync();
            await connect;

            serverSocket.Blocking = false;
            SafeSocketHandle serverHandle = serverSocket.SafeHandle;

            using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions
            {
                ServerCertificate = serverCert,
                EnabledSslProtocols = SslProtocols.Tls13,
                ClientCertificateRequired = false,
            });
            using TlsSocketSession session = NewSocketSession(ctx, serverHandle);

            using SslStream clientSsl = new SslStream(new NetworkStream(clientUnderlying, ownsSocket: false), leaveInnerStreamOpen: false, TestHelper.AllowAnyServerCertificate);
            Task clientAuth = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = serverName,
                EnabledSslProtocols = SslProtocols.Tls13,
                RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
            });

            Task serverHandshake = Task.Run(() => DriveSocketHandshakeToCompletionAsync(session));
            await Task.WhenAll(clientAuth, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));

            byte[] appBuf = new byte[TestHelper.s_ping.Length];
            Task<int> clientRead = clientSsl.ReadAsync(appBuf).AsTask();

            Assert.Equal(TlsOperationStatus.Complete, session.RequestClientCertificate());
            Assert.True(session.IsHandshakeComplete);
            Assert.Null(session.GetRemoteCertificate());

            await WriteAllOverSocketAsync(session, TestHelper.s_ping).WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Equal(TestHelper.s_ping.Length, await clientRead.WaitAsync(TimeSpan.FromSeconds(30)));
            Assert.Equal(TestHelper.s_ping, appBuf);
        }

        // Client-role socket-bound session validating the server certificate: a user
        // RemoteCertificateValidationCallback set on a client TlsSocketSession must be invoked
        // exactly once during the socket handshake and must receive the server certificate, a
        // non-null chain, and sslPolicyErrors reflecting that a certificate was surfaced. This is the
        // socket analog of ClientSession_RemoteCertificateValidationCallback_InvokedWithServerCert.
        [Theory]
        [InlineData(SslProtocols.Tls12)]
        [InlineData(SslProtocols.Tls13)]
        public async Task SocketBoundClientSession_RemoteCertificateValidationCallback_InvokedWithServerCert(SslProtocols protocol)
        {
            if (protocol == SslProtocols.Tls13 && !PlatformDetection.SupportsTls13)
            {
                return;
            }

            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            int validatorCalls = 0;
            X509Certificate2? observedServerCert = null;
            X509Chain? observedChain = null;
            SslPolicyErrors observedErrors = SslPolicyErrors.RemoteCertificateNotAvailable;

            using Socket listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            listener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            listener.Listen(1);
            int port = ((IPEndPoint)listener.LocalEndPoint!).Port;

            using Socket clientUnderlying = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            Task connect = clientUnderlying.ConnectAsync(IPAddress.Loopback, port);
            using Socket serverSocket = await listener.AcceptAsync();
            await connect;

            // The client session owns the non-blocking socket.
            clientUnderlying.Blocking = false;
            SafeSocketHandle clientHandle = clientUnderlying.SafeHandle;

            using TlsContext ctx = TlsContext.CreateClient(new SslClientAuthenticationOptions
            {
                TargetHost = serverName,
                EnabledSslProtocols = protocol,
                RemoteCertificateValidationCallback = (_, c, ch, e) =>
                {
                    Interlocked.Increment(ref validatorCalls);
                    observedServerCert = c as X509Certificate2;
                    observedChain = ch;
                    observedErrors = e;
                    return true;
                },
            });
            using TlsSocketSession session = NewSocketSession(ctx, clientHandle);

            using SslStream serverSsl = new SslStream(new NetworkStream(serverSocket, ownsSocket: false), leaveInnerStreamOpen: false);
            Task serverHandshake = serverSsl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = serverCert,
                EnabledSslProtocols = protocol,
                ClientCertificateRequired = false,
            });

            Task clientHandshake = Task.Run(() => DriveSocketHandshakeToCompletionAsync(session));
            await Task.WhenAll(clientHandshake, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));

            Assert.True(session.IsHandshakeComplete);
            Assert.True(serverSsl.IsAuthenticated);
            Assert.Equal(1, validatorCalls);
            Assert.NotNull(observedServerCert);
            Assert.Equal(serverCert.Thumbprint, observedServerCert!.Thumbprint);
            Assert.NotNull(observedChain);
            // TargetHost matches the certificate and a certificate was supplied, so neither the
            // "no certificate" nor the "name mismatch" policy error may be present. (Chain-trust
            // errors are host-dependent since the test chain isn't in the trust store, so they are
            // intentionally not asserted here.)
            Assert.Equal(SslPolicyErrors.None, observedErrors & SslPolicyErrors.RemoteCertificateNotAvailable);
            Assert.Equal(SslPolicyErrors.None, observedErrors & SslPolicyErrors.RemoteCertificateNameMismatch);

            // Do not dispose: GetRemoteCertificate can hand back an instance the session still references (clone it if it must outlive the session).
            X509Certificate2? remote = session.GetRemoteCertificate();
            Assert.NotNull(remote);
            Assert.Equal(serverCert.Thumbprint, remote!.Thumbprint);

            // Application data flows client → server after acceptance.
            byte[] ping = "PING validator"u8.ToArray();
            await WriteAllOverSocketAsync(session, ping).WaitAsync(TimeSpan.FromSeconds(30));
            byte[] got = new byte[ping.Length];
            int n = 0;
            while (n < got.Length)
            {
                int r = await serverSsl.ReadAsync(got.AsMemory(n)).AsTask().WaitAsync(TimeSpan.FromSeconds(30));
                Assert.True(r > 0);
                n += r;
            }
            Assert.Equal(ping, got);
        }

        // Client-role socket-bound session with external certificate validation: with no
        // RemoteCertificateValidationCallback configured, the socket handshake must surface
        // NeedsCertificateValidation, expose the server certificate via GetRemoteCertificate, and let
        // the caller post a verdict with SetRemoteCertificateValidationResult to complete the
        // handshake. Socket analog of ClientSession_ExternalCertificateValidation_SuspendsAndAccepts.
        [Fact]
        public async Task SocketBoundClientSession_ExternalCertificateValidation_SuspendsAndAccepts()
        {
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            using Socket listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            listener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            listener.Listen(1);
            int port = ((IPEndPoint)listener.LocalEndPoint!).Port;

            using Socket clientUnderlying = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            Task connect = clientUnderlying.ConnectAsync(IPAddress.Loopback, port);
            using Socket serverSocket = await listener.AcceptAsync();
            await connect;

            clientUnderlying.Blocking = false;
            SafeSocketHandle clientHandle = clientUnderlying.SafeHandle;

            using TlsContext ctx = TlsContext.CreateClient(new SslClientAuthenticationOptions
            {
                TargetHost = serverName,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                // Intentionally no RemoteCertificateValidationCallback — caller drives validation externally.
            });
            using TlsSocketSession session = NewSocketSession(ctx, clientHandle);

            using SslStream serverSsl = new SslStream(new NetworkStream(serverSocket, ownsSocket: false), leaveInnerStreamOpen: false);
            Task serverHandshake = serverSsl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = serverCert,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                ClientCertificateRequired = false,
            });

            bool suspensionObserved = false;
            string? observedThumbprint = null;
            Task clientHandshake = Task.Run(() => DriveSocketHandshakeWithExternalValidationAsync(
                session,
                onSuspend: () =>
                {
                    suspensionObserved = true;
                    // GetRemoteCertificate can hand back an instance the session still references; capture the thumbprint only.
                    observedThumbprint = session.GetRemoteCertificate()?.Thumbprint;
                    session.SetRemoteCertificateValidationResult(SslPolicyErrors.None);
                }));

            await Task.WhenAll(clientHandshake, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));

            Assert.True(suspensionObserved, "Caller never observed NeedsCertificateValidation on the socket path.");
            Assert.Equal(serverCert.Thumbprint, observedThumbprint);
            Assert.True(session.IsHandshakeComplete);
            Assert.True(serverSsl.IsAuthenticated);

            X509Certificate2? negotiated = session.GetRemoteCertificate();
            Assert.NotNull(negotiated);
            Assert.Equal(serverCert.Thumbprint, negotiated!.Thumbprint);

            // After accepting, application data flows client → server.
            byte[] ping = "PING external"u8.ToArray();
            await WriteAllOverSocketAsync(session, ping).WaitAsync(TimeSpan.FromSeconds(30));
            byte[] got = new byte[ping.Length];
            int n = 0;
            while (n < got.Length)
            {
                int r = await serverSsl.ReadAsync(got.AsMemory(n)).AsTask().WaitAsync(TimeSpan.FromSeconds(30));
                Assert.True(r > 0);
                n += r;
            }
            Assert.Equal(ping, got);
        }

        // Client-role socket-bound session that REJECTS the server certificate: with no callback,
        // posting a non-None verdict via SetRemoteCertificateValidationResult must fault the session
        // so subsequent Read/Write throw AuthenticationException and the rejected leaf is not
        // surfaced by GetRemoteCertificate. Socket analog of the buffered
        // ClientSession_ExternalValidation_CallbackRejectsCleanChain_FaultsSession reject path.
        [Fact]
        public async Task SocketBoundClientSession_ExternalValidation_RejectsServerCert_FaultsSession()
        {
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            using Socket listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            listener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            listener.Listen(1);
            int port = ((IPEndPoint)listener.LocalEndPoint!).Port;

            using Socket clientUnderlying = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            Task connect = clientUnderlying.ConnectAsync(IPAddress.Loopback, port);
            using Socket serverSocket = await listener.AcceptAsync();
            await connect;

            clientUnderlying.Blocking = false;
            SafeSocketHandle clientHandle = clientUnderlying.SafeHandle;

            using TlsContext ctx = TlsContext.CreateClient(new SslClientAuthenticationOptions
            {
                TargetHost = serverName,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                // No RemoteCertificateValidationCallback — caller drives validation externally.
            });
            using TlsSocketSession session = NewSocketSession(ctx, clientHandle);

            using SslStream serverSsl = new SslStream(new NetworkStream(serverSocket, ownsSocket: false), leaveInnerStreamOpen: false);
            Task serverHandshake = serverSsl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = serverCert,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                ClientCertificateRequired = false,
            });

            bool suspensionObserved = false;
            AuthenticationException? clientFault = null;
            Task clientHandshake = Task.Run(async () =>
            {
                try
                {
                    await DriveSocketHandshakeWithExternalValidationAsync(
                        session,
                        onSuspend: () =>
                        {
                            suspensionObserved = true;
                            session.SetRemoteCertificateValidationResult(SslPolicyErrors.RemoteCertificateChainErrors);
                        });
                }
                catch (AuthenticationException ex)
                {
                    // On PALs that fault the handshake mid-drive (OpenSSL 3.0+ retry-verify) the
                    // rejection surfaces from Handshake() itself; capture it as the terminal state.
                    clientFault = ex;
                }
            });

            // The server (SslStream) completes its handshake on the wire before the client's
            // app-level rejection lands (post-hoc reject path); let it finish, don't assert on it.
            await serverHandshake.WaitAsync(TimeSpan.FromSeconds(30));
            await clientHandshake.WaitAsync(TimeSpan.FromSeconds(30));

            Assert.True(suspensionObserved, "Client never observed NeedsCertificateValidation on the socket path.");

            // The rejection MUST fault the session. Either the drive threw AuthenticationException,
            // or the next application operation does.
            if (clientFault is null)
            {
                Assert.Throws<AuthenticationException>(() => session.Write("blocked"u8.ToArray(), out _));
            }

            // A refused certificate must not be surfaced to the caller.
            Assert.Null(session.GetRemoteCertificate());
        }

        // Server-role socket-bound session that REJECTS the client certificate: with
        // ClientCertificateRequired=true and no callback, the socket handshake must surface
        // NeedsCertificateValidation with the presented client cert, and posting a non-None verdict
        // must fault the server session (subsequent Write throws AuthenticationException). Socket
        // analog of ServerSession_ExternalValidation_RejectsClientCert_ServerFaultsPostHoc.
        [Theory]
        [InlineData(SslProtocols.Tls12)]
        [InlineData(SslProtocols.Tls13)]
        public async Task SocketBoundServerSession_ExternalValidation_RejectsClientCert_ServerFaults(SslProtocols protocol)
        {
            if (protocol == SslProtocols.Tls13 && !PlatformDetection.SupportsTls13)
            {
                return;
            }

            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            using X509Certificate2 clientCert = TestCertificates.GetClientCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            using Socket listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            listener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            listener.Listen(1);
            int port = ((IPEndPoint)listener.LocalEndPoint!).Port;

            using Socket clientUnderlying = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            Task connect = clientUnderlying.ConnectAsync(IPAddress.Loopback, port);
            using Socket serverSocket = await listener.AcceptAsync();
            await connect;

            serverSocket.Blocking = false;
            SafeSocketHandle serverHandle = serverSocket.SafeHandle;

            using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions
            {
                ServerCertificate = serverCert,
                EnabledSslProtocols = protocol,
                ClientCertificateRequired = true,
                // No RemoteCertificateValidationCallback — caller drives validation externally.
            });
            using TlsSocketSession session = NewSocketSession(ctx, serverHandle);

            using SslStream clientSsl = new SslStream(new NetworkStream(clientUnderlying, ownsSocket: false), leaveInnerStreamOpen: false, TestHelper.AllowAnyServerCertificate);
            Task clientAuth = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = serverName,
                EnabledSslProtocols = protocol,
                ClientCertificates = new X509CertificateCollection { clientCert },
                RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
            });

            bool suspensionObserved = false;
            string? observedClientCertThumbprint = null;
            AuthenticationException? serverFault = null;
            Task serverHandshake = Task.Run(async () =>
            {
                try
                {
                    await DriveSocketHandshakeWithExternalValidationAsync(
                        session,
                        onSuspend: () =>
                        {
                            suspensionObserved = true;
                            // Capture the thumbprint before the reject verdict disposes the pending cert.
                            using (X509Certificate2? observed = session.GetRemoteCertificate())
                            {
                                observedClientCertThumbprint = observed?.Thumbprint;
                            }
                            session.SetRemoteCertificateValidationResult(SslPolicyErrors.RemoteCertificateChainErrors);
                        });
                }
                catch (AuthenticationException ex)
                {
                    serverFault = ex;
                }
            });

            // The client's handshake completes on the wire (post-hoc reject path); let it finish.
            await clientAuth.WaitAsync(TimeSpan.FromSeconds(30));
            await serverHandshake.WaitAsync(TimeSpan.FromSeconds(30));

            Assert.True(suspensionObserved, "Server never observed NeedsCertificateValidation on the socket path.");
            Assert.NotNull(observedClientCertThumbprint);
            Assert.Equal(clientCert.Thumbprint, observedClientCertThumbprint);

            // The rejection MUST fault the server session — either from the drive or the next op.
            if (serverFault is null)
            {
                Assert.Throws<AuthenticationException>(() => session.Write("blocked"u8.ToArray(), out _));
            }

            // A refused certificate must not be surfaced to the caller.
            Assert.Null(session.GetRemoteCertificate());
        }

        // Polls Handshake() on a non-blocking socket-bound session to completion. Resolves any
        // NeedsCertificateValidation suspension via AcceptWithDefaultValidation, first invoking
        // the optional onSuspend hook so callers can assert the suspension was surfaced.
        private static async Task DriveSocketHandshakeToCompletionAsync(TlsSocketSession session, Action? onSuspend = null)
        {
            while (true)
            {
                TlsOperationStatus s = session.Handshake();
                switch (s)
                {
                    case TlsOperationStatus.Complete:
                        return;
                    case TlsOperationStatus.NeedsCertificateValidation:
                        onSuspend?.Invoke();
                        session.AcceptWithDefaultValidation();
                        continue;
                    case TlsOperationStatus.NeedMoreData:
                    case TlsOperationStatus.DestinationTooSmall:
                        await Task.Delay(5);
                        continue;
                    default:
                        throw new InvalidOperationException($"Unexpected handshake status: {s}");
                }
            }
        }

        // Drives Handshake() on a non-blocking socket-bound session, resolving a
        // NeedsCertificateValidation suspension externally: onSuspend is invoked once and is
        // responsible for posting the verdict (via SetRemoteCertificateValidationResult or
        // AcceptWithDefaultValidation). The helper applies no default policy of its own.
        private static async Task DriveSocketHandshakeWithExternalValidationAsync(TlsSocketSession session, Action onSuspend)
        {
            bool resolved = false;
            while (true)
            {
                TlsOperationStatus s = session.Handshake();
                switch (s)
                {
                    case TlsOperationStatus.Complete:
                        return;
                    case TlsOperationStatus.NeedsCertificateValidation:
                        if (!resolved)
                        {
                            onSuspend();
                            resolved = true;
                            continue;
                        }
                        await Task.Delay(5);
                        continue;
                    case TlsOperationStatus.NeedMoreData:
                    case TlsOperationStatus.DestinationTooSmall:
                        await Task.Delay(5);
                        continue;
                    default:
                        throw new InvalidOperationException($"Unexpected handshake status: {s}");
                }
            }
        }

        // Stages a single post-handshake client-certificate request over a non-blocking
        // socket-bound session. Exactly one call is sufficient and required: the caller then
        // loops on Handshake() to drive the second handshake to completion. Complete means every
        // request byte was flushed; DestinationTooSmall means the socket could not accept the
        // whole request yet and the tail is stashed in the session's pending buffer, which the
        // subsequent Handshake() loop drains before doing any handshake work. It must NOT be
        // called again before the second handshake completes: the call already re-armed the
        // handshake (IsHandshakeComplete == false), so re-entering the staging path would trip
        // the "handshake not complete" guard and throw.
        private static void StageClientCertRequestOverSocket(TlsSocketSession session)
        {
            TlsOperationStatus s = session.RequestClientCertificate();
            Assert.True(
                s == TlsOperationStatus.Complete || s == TlsOperationStatus.DestinationTooSmall,
                $"Unexpected RequestClientCertificate status: {s}");
        }

        // Encrypts and sends the whole buffer as application data over a non-blocking socket-bound session.
        private static async Task WriteAllOverSocketAsync(TlsSocketSession session, byte[] data)
        {
            int sent = 0;
            while (sent < data.Length)
            {
                TlsOperationStatus ws = session.Write(data.AsSpan(sent), out int n);
                sent += n;
                switch (ws)
                {
                    case TlsOperationStatus.Complete:
                        continue;
                    case TlsOperationStatus.DestinationTooSmall:
                        await Task.Delay(5);
                        continue;
                    default:
                        // Any other status (Closed, NeedMoreData, NeedsCertificateValidation, ...)
                        // is unexpected for an application-data write and must fail the test,
                        // regardless of whether partial progress (n > 0) was reported.
                        throw new InvalidOperationException($"Unexpected write status: {ws}");
                }
            }
        }

        // Socket-bound server session with deferred options. The handshake loop must
        // suspend on NeedsServerOptions, expose ClientHelloInfo (SNI), and continue
        // after SetContext. On the OpenSSL socket-bound fast path, the managed
        // pre-fetch loop peels the ClientHello off the socket to surface SNI, then
        // SetContext activates fd-mode with a socket-replay BIO that hands
        // those bytes to OpenSSL before the fd is consulted again.
        [Fact]
        public async Task SocketBoundSession_DeferredOptions_SelectedFromSni_Succeeds()
        {
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            using Socket listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            listener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            listener.Listen(1);
            int port = ((IPEndPoint)listener.LocalEndPoint!).Port;

            using Socket clientUnderlying = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            Task connect = clientUnderlying.ConnectAsync(IPAddress.Loopback, port);
            using Socket serverSocket = await listener.AcceptAsync();
            await connect;

            serverSocket.Blocking = false;
            SafeSocketHandle serverHandle = serverSocket.SafeHandle;

            int factoryCalls = 0;
            string? observedSni = null;

            using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions());
            using TlsContext hostCtx = TlsContext.CreateServer(new SslServerAuthenticationOptions
            {
                ServerCertificate = serverCert,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            });
            using TlsSocketSession session = NewSocketSession(ctx, serverHandle);

            using SslStream clientSsl = new SslStream(new NetworkStream(clientUnderlying, ownsSocket: false), leaveInnerStreamOpen: false, TestHelper.AllowAnyServerCertificate);
            Task clientHandshake = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = serverName,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
            });

            Task serverHandshake = Task.Run(async () =>
            {
                while (true)
                {
                    TlsOperationStatus s = session.Handshake();
                    if (s == TlsOperationStatus.Complete)
                    {
                        return;
                    }
                    if (s == TlsOperationStatus.NeedsTlsContext)
                    {
                        factoryCalls++;
                        observedSni = session.ClientHelloInfo!.Value.ServerName;
                        session.SetContext(hostCtx);
                        continue;
                    }
                    if (s == TlsOperationStatus.NeedsCertificateValidation)
                    {
                        session.AcceptWithDefaultValidation();
                        continue;
                    }
                    if (s == TlsOperationStatus.NeedMoreData || s == TlsOperationStatus.DestinationTooSmall)
                    {
                        await Task.Delay(5);
                        continue;
                    }
                    throw new InvalidOperationException($"Unexpected handshake status: {s}");
                }
            });

            await Task.WhenAll(clientHandshake, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));
            Assert.True(session.IsHandshakeComplete);
            Assert.Equal(1, factoryCalls);
            Assert.Equal(serverName, observedSni);
        }

        // Two consecutive sessions on the same TlsContext, each carrying a different SNI.
        // Verifies the deferred-options factory returns the right cert per connection and
        // that the OpenSSL socket-bound fast path picks up the freshly-set cert per session
        // (i.e. no cert leaks from a stale/preallocated shared SSL_CTX).
        [Fact]
        public async Task SocketBoundSession_DeferredOptions_MultipleSni_SelectsMatchingCert()
        {
            using X509Certificate2 certA = TestCertificates.GetServerCertificate();
            using X509Certificate2 certB = CreateSelfSignedServerCert("tls-session-vhost-b.example");
            string nameA = certA.GetNameInfo(X509NameType.SimpleName, forIssuer: false);
            const string nameB = "tls-session-vhost-b.example";

            using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions());
            using TlsContext hostCtxA = TlsContext.CreateServer(new SslServerAuthenticationOptions
            {
                ServerCertificate = certA,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            });
            using TlsContext hostCtxB = TlsContext.CreateServer(new SslServerAuthenticationOptions
            {
                ServerCertificate = certB,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            });

            for (int iter = 0; iter < 2; iter++)
            {
                string requestedSni = iter == 0 ? nameA : nameB;
                X509Certificate2 expectedCert = iter == 0 ? certA : certB;
                string? sniSeenByServer = null;
                X509Certificate2? certSeenByClient = null;

                using Socket listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                listener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
                listener.Listen(1);
                int port = ((IPEndPoint)listener.LocalEndPoint!).Port;

                using Socket clientUnderlying = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                Task connect = clientUnderlying.ConnectAsync(IPAddress.Loopback, port);
                using Socket serverSocket = await listener.AcceptAsync();
                await connect;

                serverSocket.Blocking = false;
                SafeSocketHandle serverHandle = serverSocket.SafeHandle;

                using TlsSocketSession session = NewSocketSession(ctx, serverHandle);

                using SslStream clientSsl = new SslStream(new NetworkStream(clientUnderlying, ownsSocket: false), leaveInnerStreamOpen: false);

                Task clientHandshake = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = requestedSni,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    RemoteCertificateValidationCallback = (_, cert, _, _) =>
                    {
                        // Capture the raw cert bytes: the X509Certificate handed to the callback
                        // is short-lived and gets disposed with SslStream.
                        if (cert is not null)
                        {
                            certSeenByClient = X509CertificateLoader.LoadCertificate(cert.Export(X509ContentType.Cert));
                        }
                        return true;
                    },
                });

                Task serverHandshake = Task.Run(async () =>
                {
                    while (true)
                    {
                        TlsOperationStatus s = session.Handshake();
                        if (s == TlsOperationStatus.Complete)
                        {
                            return;
                        }
                        if (s == TlsOperationStatus.NeedsTlsContext)
                        {
                            sniSeenByServer = session.ClientHelloInfo!.Value.ServerName;
                            TlsContext pickCtx = string.Equals(sniSeenByServer, nameB, StringComparison.OrdinalIgnoreCase) ? hostCtxB : hostCtxA;
                            session.SetContext(pickCtx);
                            continue;
                        }
                        if (s == TlsOperationStatus.NeedsCertificateValidation)
                        {
                            session.AcceptWithDefaultValidation();
                            continue;
                        }
                        if (s == TlsOperationStatus.NeedMoreData || s == TlsOperationStatus.DestinationTooSmall)
                        {
                            await Task.Delay(5);
                            continue;
                        }
                        throw new InvalidOperationException($"Unexpected handshake status: {s}");
                    }
                });

                await Task.WhenAll(clientHandshake, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));

                Assert.True(session.IsHandshakeComplete);
                Assert.Equal(requestedSni, sniSeenByServer);
                Assert.NotNull(certSeenByClient);
                Assert.Equal(expectedCert.Thumbprint, certSeenByClient!.Thumbprint);
                certSeenByClient.Dispose();
            }
        }

        // ApplicationProtocols supplied in the deferred SetContext call must survive
        // the handoff onto the fd-mode replay-BIO path and be honored by OpenSSL's ALPN
        // selection callback.
        [Fact]
        public async Task SocketBoundSession_DeferredOptions_WithAlpn_NegotiatesProtocol()
        {
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            using Socket listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            listener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            listener.Listen(1);
            int port = ((IPEndPoint)listener.LocalEndPoint!).Port;

            using Socket clientUnderlying = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            Task connect = clientUnderlying.ConnectAsync(IPAddress.Loopback, port);
            using Socket serverSocket = await listener.AcceptAsync();
            await connect;

            serverSocket.Blocking = false;
            SafeSocketHandle serverHandle = serverSocket.SafeHandle;

            using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions());
            using TlsContext hostCtx = TlsContext.CreateServer(new SslServerAuthenticationOptions
            {
                ServerCertificate = serverCert,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                ApplicationProtocols = new List<SslApplicationProtocol> { SslApplicationProtocol.Http2 },
            });
            using TlsSocketSession session = NewSocketSession(ctx, serverHandle);

            using SslStream clientSsl = new SslStream(new NetworkStream(clientUnderlying, ownsSocket: false), leaveInnerStreamOpen: false, TestHelper.AllowAnyServerCertificate);
            Task clientHandshake = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = serverName,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                ApplicationProtocols = new List<SslApplicationProtocol> { SslApplicationProtocol.Http2, SslApplicationProtocol.Http11 },
                RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
            });

            Task serverHandshake = Task.Run(async () =>
            {
                while (true)
                {
                    TlsOperationStatus s = session.Handshake();
                    if (s == TlsOperationStatus.Complete)
                    {
                        return;
                    }
                    if (s == TlsOperationStatus.NeedsTlsContext)
                    {
                        session.SetContext(hostCtx);
                        continue;
                    }
                    if (s == TlsOperationStatus.NeedsCertificateValidation)
                    {
                        session.AcceptWithDefaultValidation();
                        continue;
                    }
                    if (s == TlsOperationStatus.NeedMoreData || s == TlsOperationStatus.DestinationTooSmall)
                    {
                        await Task.Delay(5);
                        continue;
                    }
                    throw new InvalidOperationException($"Unexpected handshake status: {s}");
                }
            });

            await Task.WhenAll(clientHandshake, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));
            Assert.True(session.IsHandshakeComplete);
            Assert.Equal(SslApplicationProtocol.Http2, clientSsl.NegotiatedApplicationProtocol);
        }

        // Deferred SetContext with an EnabledSslProtocols set that has no overlap
        // with the client's ClientHello must fail the handshake cleanly (no crash, no hang)
        // via the socket-replay BIO path.
        [Fact]
        public async Task SocketBoundSession_DeferredOptions_ProtocolMismatch_Fails()
        {
            if (!PlatformDetection.SupportsTls13)
            {
                // Test uses TLS 1.3 on the server side; skip where TLS 1.3 is unavailable
                // (macOS SecureTransport, Windows Server 2019 legacy SCHANNEL_CRED path, etc.).
                return;
            }

            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            using Socket listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            listener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            listener.Listen(1);
            int port = ((IPEndPoint)listener.LocalEndPoint!).Port;

            using Socket clientUnderlying = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            Task connect = clientUnderlying.ConnectAsync(IPAddress.Loopback, port);
            using Socket serverSocket = await listener.AcceptAsync();
            await connect;

            serverSocket.Blocking = false;
            SafeSocketHandle serverHandle = serverSocket.SafeHandle;

            using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions());
            using TlsContext hostCtx = TlsContext.CreateServer(new SslServerAuthenticationOptions
            {
                ServerCertificate = serverCert,
                EnabledSslProtocols = SslProtocols.Tls13,
            });
            using TlsSocketSession session = NewSocketSession(ctx, serverHandle);

            using SslStream clientSsl = new SslStream(new NetworkStream(clientUnderlying, ownsSocket: false), leaveInnerStreamOpen: false, TestHelper.AllowAnyServerCertificate);
            Task clientHandshake = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = serverName,
                EnabledSslProtocols = SslProtocols.Tls12,
                RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
            });

            Task serverHandshake = Task.Run(async () =>
            {
                while (true)
                {
                    TlsOperationStatus s = session.Handshake();
                    if (s == TlsOperationStatus.Complete)
                    {
                        return;
                    }
                    if (s == TlsOperationStatus.NeedsTlsContext)
                    {
                        session.SetContext(hostCtx);
                        continue;
                    }
                    if (s == TlsOperationStatus.NeedsCertificateValidation)
                    {
                        session.AcceptWithDefaultValidation();
                        continue;
                    }
                    if (s == TlsOperationStatus.NeedMoreData || s == TlsOperationStatus.DestinationTooSmall)
                    {
                        await Task.Delay(5);
                        continue;
                    }
                    throw new InvalidOperationException($"Unexpected handshake status: {s}");
                }
            });

            await Assert.ThrowsAnyAsync<AuthenticationException>(() => serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));

            // Client side may fail with either AuthenticationException or IOException depending
            // on how quickly the server-side alert lands; either is acceptable.
            await Assert.ThrowsAnyAsync<Exception>(() => clientHandshake).WaitAsync(TimeSpan.FromSeconds(30));
            Assert.False(session.IsHandshakeComplete);
        }

        private static X509Certificate2 CreateSelfSignedServerCert(string commonName)
        {
            using System.Security.Cryptography.RSA rsa = System.Security.Cryptography.RSA.Create(2048);
            var req = new CertificateRequest($"CN={commonName}", rsa, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1);
            req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
            req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new System.Security.Cryptography.OidCollection { new System.Security.Cryptography.Oid("1.3.6.1.5.5.7.3.1") }, false));
            req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, false));
            var san = new SubjectAlternativeNameBuilder();
            san.AddDnsName(commonName);
            req.CertificateExtensions.Add(san.Build());
            X509Certificate2 cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));
            if (OperatingSystem.IsWindows())
            {
                X509Certificate2 fromPfx = X509CertificateLoader.LoadPkcs12(cert.Export(X509ContentType.Pfx), (string?)null);
                cert.Dispose();
                return fromPfx;
            }
            return cert;
        }

        [Theory]
        [InlineData(1, 0)]
        [InlineData(58, 0)]
        [InlineData(1, 20 * 1024)]
        public void ServerSession_FragmentedClientHello_IncrementalInput(int fragmentSize, int paddingLength)
        {
            byte[] source = paddingLength == 0
                ? TlsFrameHelperTests.ClientHello.ToArray()
                : TlsFrameHelperTests.CreatePaddedClientHello(paddingLength);
            byte[] hello = TlsFrameHelperTests.FragmentHello(source, fragmentSize);
            using TlsContext context = TlsContext.CreateServer(new SslServerAuthenticationOptions());
            using TlsBufferSession session = NewBufferSession(context);
            byte[] destination = new byte[CipherBufSize];
            int increment = paddingLength == 0 ? 1 : TlsFrameHelper.HeaderSize + fragmentSize;

            for (int length = increment; length < hello.Length; length += increment)
            {
                Assert.Equal(TlsOperationStatus.NeedMoreData,
                    session.Handshake(hello.AsSpan(0, length), destination, out int consumed, out int written));
                Assert.Equal(0, consumed);
                Assert.Equal(0, written);
                Assert.Null(session.ClientHelloInfo);
            }

            Assert.Equal(TlsOperationStatus.NeedsTlsContext,
                session.Handshake(hello, destination, out int bytesConsumed, out int bytesWritten));
            Assert.Equal(0, bytesConsumed);
            Assert.Equal(0, bytesWritten);
            Assert.Equal(paddingLength == 0 ? "10.211.55.2" : new string('a', 19), session.ClientHelloInfo!.Value.ServerName);
            Assert.Equal(hello, GetClientHelloBytesHelper(session));
        }

        [Theory]
        [InlineData(InvalidHelloKind.EmptyRecord)]
        [InlineData(InvalidHelloKind.InterleavedRecord)]
        [InlineData(InvalidHelloKind.OversizedHandshake)]
        [InlineData(InvalidHelloKind.OversizedRecord)]
        [InlineData(InvalidHelloKind.OversizedRecordHeader)]
        [InlineData(InvalidHelloKind.InvalidRecordHeader)]
        [InlineData(InvalidHelloKind.MalformedBody)]
        [InlineData(InvalidHelloKind.ExcessiveFraming)]
        public void ServerSession_FragmentedClientHello_InvalidFramingThrows(InvalidHelloKind invalidKind)
        {
            byte[] hello = TlsFrameHelperTests.CreateInvalidClientHello(invalidKind);
            using TlsContext context = TlsContext.CreateServer(new SslServerAuthenticationOptions());
            using TlsBufferSession session = NewBufferSession(context);
            byte[] destination = new byte[CipherBufSize];
            Assert.Throws<AuthenticationException>(() => session.Handshake(hello, destination, out _, out _));
            Assert.Null(session.ClientHelloInfo);
            Assert.Equal(0, session.GetClientHelloLength());
        }

        [Theory]
        [InlineData(0)]
        [InlineData(0x7F)]
        [InlineData(0xFF)]
        public void ServerSession_FragmentedClientHello_RecordMinorVersion(byte minorVersion)
        {
            byte[] source = TlsFrameHelperTests.ClientHello.ToArray();
            source[2] = minorVersion;
            byte[] hello = TlsFrameHelperTests.FragmentHello(source, 1);
            using TlsContext context = TlsContext.CreateServer(new SslServerAuthenticationOptions());
            using TlsBufferSession session = NewBufferSession(context);

            Assert.Equal(TlsOperationStatus.NeedsTlsContext,
                session.Handshake(hello, new byte[CipherBufSize], out int consumed, out int written));
            Assert.Equal(0, consumed);
            Assert.Equal(0, written);
            Assert.Equal("10.211.55.2", session.ClientHelloInfo!.Value.ServerName);
            Assert.True((session.ClientHelloInfo.Value.SslProtocols & SslProtocols.Tls13) != 0);
            Assert.Equal(hello, GetClientHelloBytesHelper(session));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(58)]
        public async Task ServerSession_GetClientHelloBytes_BufferedPath_ReturnsWireBytes(int fragmentSize)
        {
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
            byte[]? expectedHello = null;
            using var clientWrapper = new DelegateDelegatingStream(clientStream)
            {
                WriteAsyncMemoryFunc = (buffer, token) =>
                {
                    if (expectedHello is null && !buffer.IsEmpty)
                    {
                        expectedHello = fragmentSize == 0
                            ? buffer.ToArray()
                            : TlsFrameHelperTests.FragmentHello(buffer.Span, fragmentSize);
                        buffer = expectedHello;
                    }

                    return clientStream.WriteAsync(buffer, token);
                }
            };
            using (clientStream)
            using (serverStream)
            using (SslStream clientSsl = new SslStream(clientWrapper, leaveInnerStreamOpen: false, TestHelper.AllowAnyServerCertificate))
            {
                using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions
                {
                    ServerCertificate = serverCert,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                });
                using TlsBufferSession session = NewBufferSession(ctx);

                Task clientHandshake = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = serverName,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
                });

                Task serverHandshake = DriveHandshakeAsync(session, serverStream);

                await Task.WhenAll(clientHandshake, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));
                Assert.True(session.IsHandshakeComplete);

                // Capture bytes via ToArray so we can assert on the shape without re-entering GetClientHelloBytes.
                byte[] bytes = GetClientHelloBytesHelper(session);
                Assert.Equal(expectedHello, bytes);
                Assert.True(bytes.Length >= 5, $"ClientHello smaller than TLS record header: {bytes.Length}");
                // TLS handshake record: content-type 0x16, TLS 1.0/1.2 legacy version 0x0301/0x0303 in header,
                // then 2-byte length, then message body starting with handshake type 0x01 (client_hello).
                Assert.Equal(0x16, bytes[0]);
                int payloadLen = (bytes[3] << 8) | bytes[4];
                Assert.Equal(fragmentSize == 0 ? bytes.Length : 5 + fragmentSize, 5 + payloadLen);
                Assert.Equal(0x01, bytes[5]);

                // ClientHelloInfo and TargetHostName are also populated on the options-up-front path.
                Assert.NotNull(session.ClientHelloInfo);
                Assert.Equal(serverName, session.ClientHelloInfo!.Value.ServerName);
                Assert.True((session.ClientHelloInfo.Value.SslProtocols & session.NegotiatedProtocol) == session.NegotiatedProtocol);
                Assert.Equal(serverName, session.TargetHostName);
            }
        }

        [Fact]
        public async Task ServerSession_GetClientHelloBytes_DeferredFlow_AvailableDuringAndAfterCallback()
        {
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            byte[]? bytesDuringCallback = null;

            (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
            using (clientStream)
            using (serverStream)
            using (SslStream clientSsl = new SslStream(clientStream, leaveInnerStreamOpen: false, TestHelper.AllowAnyServerCertificate))
            {
                using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions());
                using TlsBufferSession session = NewBufferSession(ctx);

                Task clientHandshake = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = serverName,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
                });

                using TlsContext hostCtx = TlsContext.CreateServer(new SslServerAuthenticationOptions
                {
                    ServerCertificate = serverCert,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                });

                Task serverHandshake = DriveHandshakeAsync(session, serverStream, hello =>
                {
                    bytesDuringCallback = GetClientHelloBytesHelper(session);
                    return hostCtx;
                });

                await Task.WhenAll(clientHandshake, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));
                Assert.True(session.IsHandshakeComplete);

                Assert.NotNull(bytesDuringCallback);
                Assert.Equal(0x16, bytesDuringCallback![0]);
                Assert.Equal(0x01, bytesDuringCallback[5]);

                // Bytes stay available post-handshake and match what we captured during the callback.
                byte[] bytesAfter = GetClientHelloBytesHelper(session);
                Assert.Equal(bytesDuringCallback, bytesAfter);
            }
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsNotWindows))]
        public Task SocketBoundSession_GetClientHelloBytes_ReturnsWireBytes() =>
            VerifySocketClientHelloCapture(SslProtocols.Tls12 | SslProtocols.Tls13, 0, deferredOptions: false);

        public static IEnumerable<object[]> SocketClientHelloCaptureData()
        {
            foreach (SslProtocols protocol in SslProtocolSupport.EnumerateSupportedProtocols(SslProtocols.Tls12 | SslProtocols.Tls13, true))
            {
                foreach (int fragmentSize in new[] { 0, 1, 58 })
                {
                    yield return new object[] { protocol, fragmentSize, false };
                    yield return new object[] { protocol, fragmentSize, true };
                }
            }
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsOpenSslSupported))]
        [MemberData(nameof(SocketClientHelloCaptureData))]
        public Task SocketBoundSession_ClientHelloCapture_HandshakeAndReplay(
            SslProtocols protocol, int fragmentSize, bool deferredOptions) =>
            VerifySocketClientHelloCapture(protocol, fragmentSize, deferredOptions);

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsOpenSslSupported), nameof(PlatformDetection.SupportsTls13))]
        [InlineData(false)]
        [InlineData(true)]
        public Task SocketBoundSession_ClientHelloCapture_ReadAheadReplaysSurplus(bool deferredOptions) =>
            VerifySocketClientHelloCapture(SslProtocols.Tls13, 1, deferredOptions, appendCompatibilityRecord: true);

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsOpenSslSupported))]
        [InlineData(false)]
        [InlineData(true)]
        public async Task SocketBoundSession_ClientHelloCapture_ReadAheadPreservesFatalAlert(bool deferredOptions)
        {
            using X509Certificate2 certificate = TestCertificates.GetServerCertificate();
            using TlsContext hostContext = TlsContext.CreateServer(new SslServerAuthenticationOptions
            {
                ServerCertificate = certificate,
                EnabledSslProtocols = SslProtocols.Tls12,
                AllowTlsResume = false
            });
            using TlsContext bootstrap = TlsContext.CreateServer(new SslServerAuthenticationOptions());
            (NetworkStream clientTransport, NetworkStream serverTransport) = TestHelper.GetConnectedTcpStreams();
            using (clientTransport)
            using (serverTransport)
            using (var cts = new CancellationTokenSource(TestConfiguration.PassingTestTimeout))
            {
                serverTransport.Socket.Blocking = false;
                using TlsSocketSession session = NewSocketSession(
                    deferredOptions ? bootstrap : hostContext, serverTransport.Socket.SafeHandle);
                var helloWritten = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
                using var wrapper = new DelegateDelegatingStream(clientTransport)
                {
                    WriteAsyncMemoryFunc = async (buffer, token) =>
                    {
                        byte[] hello = TlsFrameHelperTests.FragmentHello(buffer.Span, 58);
                        byte[] wire = new byte[hello.Length + 7];
                        hello.CopyTo(wire, 0);
                        new byte[] { 21, 3, 3, 0, 2, 2, 40 }.CopyTo(wire, hello.Length);
                        await clientTransport.WriteAsync(wire, token);
                        helloWritten.TrySetResult(hello);
                    },
                    ReadAsyncMemoryFunc = async (_, token) =>
                    {
                        await Task.Delay(Timeout.Infinite, token);
                        return 0;
                    }
                };
                using var client = new SslStream(wrapper);
                Task authentication = client.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = "fragmented.example",
                    EnabledSslProtocols = SslProtocols.Tls12,
                    AllowTlsResume = false,
                    RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate
                }, cts.Token);

                try
                {
                    byte[] hello = await helloWritten.Task.WaitAsync(cts.Token);
                    Assert.InRange(hello.Length + 7, 1, 4096);
                    while (serverTransport.Socket.Available < hello.Length + 7)
                    {
                        await Task.Delay(1, cts.Token);
                    }

                    if (deferredOptions)
                    {
                        Assert.Equal(TlsOperationStatus.NeedsTlsContext, await WaitForSocketClientHelloAsync(session));
                        Assert.Equal(0, serverTransport.Socket.Available);
                        session.SetContext(hostContext);
                    }

                    await Assert.ThrowsAsync<AuthenticationException>(() => WaitForSocketClientHelloAsync(session));
                    Assert.Equal(0, serverTransport.Socket.Available);
                    Assert.Equal(hello, GetClientHelloBytesHelper(session));
                }
                finally
                {
                    cts.Cancel();
                    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => authentication);
                }
            }
        }

        private static async Task VerifySocketClientHelloCapture(
            SslProtocols protocol, int fragmentSize, bool deferredOptions, bool appendCompatibilityRecord = false)
        {
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);
            (NetworkStream clientTransport, NetworkStream serverTransport) = TestHelper.GetConnectedTcpStreams();
            using (clientTransport)
            using (serverTransport)
            using (var cts = new CancellationTokenSource(TestConfiguration.PassingTestTimeout))
            {
                serverTransport.Socket.Blocking = false;
                using TlsContext hostContext = TlsContext.CreateServer(new SslServerAuthenticationOptions
                {
                    ServerCertificate = serverCert,
                    EnabledSslProtocols = protocol,
                    AllowTlsResume = false,
                    ApplicationProtocols = [SslApplicationProtocol.Http2]
                });
                using TlsContext bootstrap = TlsContext.CreateServer(new SslServerAuthenticationOptions());
                using TlsSocketSession session = NewSocketSession(
                    deferredOptions ? bootstrap : hostContext, serverTransport.Socket.SafeHandle);
                byte[]? expectedHello = null;
                using var wrapper = new DelegateDelegatingStream(clientTransport)
                {
                    WriteAsyncMemoryFunc = (buffer, token) =>
                    {
                        if (expectedHello is null && !buffer.IsEmpty)
                        {
                            expectedHello = fragmentSize == 0
                                ? buffer.ToArray()
                                : TlsFrameHelperTests.FragmentHello(buffer.Span, fragmentSize);
                            buffer = expectedHello;
                            if (appendCompatibilityRecord)
                            {
                                byte[] wire = new byte[expectedHello.Length + 6];
                                expectedHello.CopyTo(wire, 0);
                                new byte[] { 20, 3, 3, 0, 1, 1 }.CopyTo(wire, expectedHello.Length);
                                buffer = wire;
                            }
                        }

                        return clientTransport.WriteAsync(buffer, token);
                    }
                };
                using var clientSsl = new SslStream(wrapper);
                Task clientHandshake = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = serverName,
                    EnabledSslProtocols = protocol,
                    AllowTlsResume = false,
                    ApplicationProtocols = [SslApplicationProtocol.Http2],
                    RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate
                }, cts.Token);
                int contextSelections = 0;
                byte[]? helloAtSelection = null;
                Task serverHandshake = Task.Run(async () =>
                {
                    while (!session.IsHandshakeComplete)
                    {
                        switch (session.Handshake())
                        {
                            case TlsOperationStatus.Complete:
                                break;
                            case TlsOperationStatus.NeedsTlsContext:
                                contextSelections++;
                                Assert.True(deferredOptions);
                                Assert.Equal(serverName, session.ClientHelloInfo!.Value.ServerName);
                                helloAtSelection = GetClientHelloBytesHelper(session);
                                Assert.Equal(TlsOperationStatus.NeedsTlsContext, session.Handshake());
                                session.SetContext(hostContext);
                                break;
                            case TlsOperationStatus.NeedsCertificateValidation:
                                session.AcceptWithDefaultValidation();
                                break;
                            case TlsOperationStatus.NeedMoreData:
                            case TlsOperationStatus.DestinationTooSmall:
                                await Task.Delay(1, cts.Token);
                                break;
                            default:
                                Assert.Fail("Unexpected socket handshake status.");
                                break;
                        }
                    }
                });

                try
                {
                    await TestConfiguration.WhenAllOrAnyFailedWithTimeout(clientHandshake, serverHandshake);
                    Assert.True(session.IsHandshakeComplete);
                    Assert.Equal(deferredOptions ? 1 : 0, contextSelections);
                    Assert.Equal(expectedHello, GetClientHelloBytesHelper(session));
                    if (deferredOptions)
                    {
                        Assert.Equal(expectedHello, helloAtSelection);
                    }

                    Assert.Equal(serverName, session.ClientHelloInfo!.Value.ServerName);
                    Assert.Equal(serverName, session.TargetHostName);
                    Assert.True((session.ClientHelloInfo.Value.SslProtocols & session.NegotiatedProtocol) == session.NegotiatedProtocol);
                    Assert.Equal(SslApplicationProtocol.Http2, session.NegotiatedApplicationProtocol);
                    await WriteAllOverSocketAsync(session, TestHelper.s_ping).WaitAsync(cts.Token);
                    byte[] received = new byte[TestHelper.s_ping.Length];
                    await clientSsl.ReadExactlyAsync(received, cts.Token);
                    Assert.Equal(TestHelper.s_ping, received);
                }
                finally
                {
                    cts.Cancel();
                }
            }
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsOpenSslSupported))]
        [InlineData(0)]
        [InlineData(0x7F)]
        [InlineData(0xFF)]
        public async Task SocketBoundSession_ClientHelloCapture_RecordMinorVersion(byte minorVersion)
        {
            byte[] source = TlsFrameHelperTests.ClientHello.ToArray();
            source[2] = minorVersion;
            byte[] hello = TlsFrameHelperTests.FragmentHello(source, 1);
            byte[] wire = new byte[hello.Length + 6];
            hello.CopyTo(wire, 0);
            new byte[] { 23, 3, 3, 0, 1, 42 }.CopyTo(wire, hello.Length);
            (NetworkStream client, NetworkStream server) = TestHelper.GetConnectedTcpStreams();
            using (client)
            using (server)
            {
                server.Socket.Blocking = false;
                using TlsContext context = TlsContext.CreateServer(new SslServerAuthenticationOptions());
                using TlsSocketSession session = NewSocketSession(context, server.Socket.SafeHandle);
                await client.WriteAsync(wire);

                Assert.Equal(TlsOperationStatus.NeedsTlsContext, await WaitForSocketClientHelloAsync(session));
                Assert.Equal("10.211.55.2", session.ClientHelloInfo!.Value.ServerName);
                Assert.True((session.ClientHelloInfo.Value.SslProtocols & SslProtocols.Tls13) != 0);
                Assert.Equal(hello, GetClientHelloBytesHelper(session));
                Assert.False(session.TryGetClientHelloBytes(new byte[hello.Length - 1], out int written));
                Assert.Equal(0, written);
            }
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsOpenSslSupported))]
        [InlineData(1, 0, 1)]
        [InlineData(58, 0, 5)]
        [InlineData(16 * 1024, 20 * 1024, 4096)]
        [InlineData(1, 20 * 1024, 4096)]
        public async Task SocketBoundSession_ClientHelloCapture_IncrementalInput(
            int fragmentSize, int paddingLength, int writeSize)
        {
            byte[] source = paddingLength == 0
                ? TlsFrameHelperTests.ClientHello.ToArray()
                : TlsFrameHelperTests.CreatePaddedClientHello(paddingLength);
            byte[] hello = TlsFrameHelperTests.FragmentHello(source, fragmentSize);
            (NetworkStream client, NetworkStream server) = TestHelper.GetConnectedTcpStreams();
            using (client)
            using (server)
            {
                server.Socket.Blocking = false;
                using TlsContext context = TlsContext.CreateServer(new SslServerAuthenticationOptions());
                using TlsSocketSession session = NewSocketSession(context, server.Socket.SafeHandle);
                Assert.Equal(TlsOperationStatus.NeedMoreData, session.Handshake());
                Assert.Equal(0, session.GetClientHelloLength());

                for (int offset = 0; offset < hello.Length;)
                {
                    int length = Math.Min(writeSize, hello.Length - offset);
                    await client.WriteAsync(hello.AsMemory(offset, length));
                    offset += length;
                    if (offset < hello.Length)
                    {
                        Assert.Equal(TlsOperationStatus.NeedMoreData, session.Handshake());
                        Assert.Null(session.ClientHelloInfo);
                        Assert.Equal(0, session.GetClientHelloLength());
                        Assert.Equal(TlsOperationStatus.NeedMoreData, session.Handshake());
                    }
                    else
                    {
                        Assert.Equal(TlsOperationStatus.NeedsTlsContext, await WaitForSocketClientHelloAsync(session));
                    }
                }

                Assert.Equal(paddingLength == 0 ? "10.211.55.2" : new string('a', 19), session.ClientHelloInfo!.Value.ServerName);
                Assert.Equal(hello, GetClientHelloBytesHelper(session));
                Assert.Equal(TlsOperationStatus.NeedsTlsContext, session.Handshake());
            }
        }

        [Theory]
        [InlineData(InvalidHelloKind.EmptyRecord)]
        [InlineData(InvalidHelloKind.InterleavedRecord)]
        [InlineData(InvalidHelloKind.OversizedHandshake)]
        [InlineData(InvalidHelloKind.OversizedRecord)]
        [InlineData(InvalidHelloKind.OversizedRecordHeader)]
        [InlineData(InvalidHelloKind.InvalidRecordHeader)]
        [InlineData(InvalidHelloKind.MalformedBody)]
        [InlineData(InvalidHelloKind.ExcessiveFraming)]
        public async Task SocketBoundSession_ClientHelloCapture_InvalidFramingThrows(InvalidHelloKind invalidKind)
        {
            byte[] hello = TlsFrameHelperTests.CreateInvalidClientHello(invalidKind);
            (NetworkStream client, NetworkStream server) = TestHelper.GetConnectedTcpStreams();
            using (client)
            using (server)
            {
                server.Socket.Blocking = false;
                using TlsContext context = TlsContext.CreateServer(new SslServerAuthenticationOptions());
                using TlsSocketSession session = NewSocketSession(context, server.Socket.SafeHandle);
                using var cts = new CancellationTokenSource(TestConfiguration.PassingTestTimeout);
                Task write = client.WriteAsync(hello, cts.Token).AsTask();
                try
                {
                    await Assert.ThrowsAsync<AuthenticationException>(() => WaitForSocketClientHelloAsync(session));
                    Assert.Null(session.ClientHelloInfo);
                    Assert.Equal(0, session.GetClientHelloLength());
                }
                finally
                {
                    cts.Cancel();
                }

                try
                {
                    await write;
                }
                catch (OperationCanceledException) when (cts.IsCancellationRequested)
                {
                }
            }
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsOpenSslSupported))]
        [InlineData(1)]
        [InlineData(4)]
        [InlineData(5)]
        [InlineData(63)]
        public async Task SocketBoundSession_ClientHelloCapture_TruncatedInputThrows(int prefixLength)
        {
            byte[] hello = TlsFrameHelperTests.FragmentHello(TlsFrameHelperTests.ClientHello, 58);
            (NetworkStream client, NetworkStream server) = TestHelper.GetConnectedTcpStreams();
            using (client)
            using (server)
            {
                server.Socket.Blocking = false;
                using TlsContext context = TlsContext.CreateServer(new SslServerAuthenticationOptions());
                using TlsSocketSession session = NewSocketSession(context, server.Socket.SafeHandle);
                await client.WriteAsync(hello.AsMemory(0, prefixLength));
                Assert.Equal(TlsOperationStatus.NeedMoreData, session.Handshake());
                Assert.Equal(0, session.GetClientHelloLength());
                client.Socket.Shutdown(SocketShutdown.Send);
                await Assert.ThrowsAsync<IOException>(() => WaitForSocketClientHelloAsync(session));
            }
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsOpenSslSupported))]
        public async Task SocketBoundSession_ClientHelloCapture_UnifiedHello()
        {
            byte[] hello = TlsFrameHelperTests.s_UnifiedHello;
            (NetworkStream client, NetworkStream server) = TestHelper.GetConnectedTcpStreams();
            using (client)
            using (server)
            {
                server.Socket.Blocking = false;
                using TlsContext context = TlsContext.CreateServer(new SslServerAuthenticationOptions());
                using TlsSocketSession session = NewSocketSession(context, server.Socket.SafeHandle);
                await client.WriteAsync(hello);
                Assert.Equal(TlsOperationStatus.NeedsTlsContext, await WaitForSocketClientHelloAsync(session));
                Assert.Equal(string.Empty, session.ClientHelloInfo!.Value.ServerName);
                Assert.Equal(hello, GetClientHelloBytesHelper(session));
            }
        }

        private static async Task<TlsOperationStatus> WaitForSocketClientHelloAsync(TlsSocketSession session)
        {
            using var cts = new CancellationTokenSource(TestConfiguration.PassingTestTimeout);
            while (true)
            {
                TlsOperationStatus status = session.Handshake();
                if (status != TlsOperationStatus.NeedMoreData)
                {
                    return status;
                }

                await Task.Delay(1, cts.Token);
            }
        }

        public enum ClientHelloPeekFailure
        {
            PeerClosed,
            PeerReset,
            OversizedRecord,
        }

        // Transport failures report IOException; invalid TLS framing reports
        // AuthenticationException. Neither message should claim an OpenSSL error
        // or leave an unformatted placeholder.
        [Theory]
        [InlineData(ClientHelloPeekFailure.PeerClosed)]
        [InlineData(ClientHelloPeekFailure.PeerReset)]
        [InlineData(ClientHelloPeekFailure.OversizedRecord)]
        [PlatformSpecific(TestPlatforms.Linux)]
        public async Task SocketBoundServerSession_ClientHelloPeekFails_ThrowsWithMessage(ClientHelloPeekFailure failure)
        {
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();

            using Socket listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            listener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            listener.Listen(1);
            int port = ((IPEndPoint)listener.LocalEndPoint!).Port;

            using Socket clientUnderlying = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            Task connect = clientUnderlying.ConnectAsync(IPAddress.Loopback, port);
            using Socket serverSocket = await listener.AcceptAsync();
            await connect;
            serverSocket.Blocking = false;

            using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions
            {
                ServerCertificate = serverCert,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            });
            using TlsSocketSession session = NewSocketSession(ctx, serverSocket.SafeHandle);

            switch (failure)
            {
                case ClientHelloPeekFailure.PeerClosed:
                    clientUnderlying.Shutdown(SocketShutdown.Send);
                    break;
                case ClientHelloPeekFailure.PeerReset:
                    clientUnderlying.LingerState = new LingerOption(true, 0);
                    clientUnderlying.Close();
                    break;
                case ClientHelloPeekFailure.OversizedRecord:
                    // Handshake record header announcing a 65535-byte fragment.
                    clientUnderlying.Send(new byte[] { 0x16, 0x03, 0x01, 0xFF, 0xFF });
                    break;
            }

            Exception ex = failure == ClientHelloPeekFailure.OversizedRecord
                ? await Assert.ThrowsAsync<AuthenticationException>(() => WaitForSocketClientHelloAsync(session))
                : await Assert.ThrowsAsync<IOException>(() => WaitForSocketClientHelloAsync(session));

            // No OpenSSL call failed, so the message must not claim an OpenSSL error.
            Assert.DoesNotContain("{0}", ex.Message);
            Assert.DoesNotContain("OpenSSL", ex.Message);
        }

        [Fact]
        public void ClientSession_GetClientHelloBytes_Throws()
        {
            using TlsContext ctx = TlsContext.CreateClient(new SslClientAuthenticationOptions
            {
                TargetHost = "example.com",
            });
            using TlsBufferSession session = NewBufferSession(ctx);

            Assert.Throws<InvalidOperationException>(() => GetClientHelloBytesHelper(session));
        }

        // Regression: SetContext used to acquire credentials into the shared
        // TlsContext.CredentialsHandle (via EnsureCredentialsAcquired), so the first
        // session to resolve to a tenant would stamp its credentials into the shared
        // bootstrap and every subsequent session would inherit them regardless of
        // which tenant it resolved to. Same class of bug as SetClientCertificateContext;
        // fix is per-session credentials. Run several server sessions in parallel on a
        // single bootstrap TlsContext, each resolving to a distinct per-tenant cert,
        // and verify every client sees the correct server cert.
        [Fact]
        public async Task SetContext_ConcurrentSessionsOnSharedBootstrap_DoNotRace()
        {
            const int SessionCount = 4;
            X509Certificate2[] serverCerts = new X509Certificate2[SessionCount];
            TlsContext[] tenantCtx = new TlsContext[SessionCount];
            string?[] observedThumbprints = new string?[SessionCount];
            for (int i = 0; i < SessionCount; i++)
            {
                serverCerts[i] = CreateSelfSignedServerCert($"tls-session-tenant-{i}.example");
                tenantCtx[i] = TlsContext.CreateServer(new SslServerAuthenticationOptions
                {
                    ServerCertificate = serverCerts[i],
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    ClientCertificateRequired = false,
                });
            }

            try
            {
                // One shared bootstrap TlsContext (no cert baked in) across all sessions.
                using TlsContext bootstrap = TlsContext.CreateServer(new SslServerAuthenticationOptions());

                Task[] tasks = new Task[SessionCount];
                for (int i = 0; i < SessionCount; i++)
                {
                    int idx = i;
                    tasks[i] = Task.Run(() => RunServerTenantSessionAsync(bootstrap, tenantCtx[idx], serverCerts[idx].GetNameInfo(X509NameType.SimpleName, forIssuer: false), observedThumbprints, idx));
                }

                await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(60));

                for (int i = 0; i < SessionCount; i++)
                {
                    Assert.Equal(serverCerts[i].Thumbprint, observedThumbprints[i]);
                }
            }
            finally
            {
                for (int i = 0; i < SessionCount; i++)
                {
                    tenantCtx[i]?.Dispose();
                    serverCerts[i]?.Dispose();
                }
            }
        }

        private static async Task RunServerTenantSessionAsync(
            TlsContext bootstrap, TlsContext tenantCtx, string sni,
            string?[] observedThumbprints, int slot)
        {
            (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
            using (clientStream)
            using (serverStream)
            using (SslStream clientSsl = new SslStream(clientStream, leaveInnerStreamOpen: false,
                (_, c, _, _) =>
                {
                    observedThumbprints[slot] = (c as X509Certificate2)?.Thumbprint;
                    return true;
                }))
            {
                Task clientHandshake = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = sni,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                });

                using TlsBufferSession session = NewBufferSession(bootstrap);
                Task serverHandshake = DriveHandshakeAsync(session, serverStream, _ => tenantCtx);

                await Task.WhenAll(clientHandshake, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));
                Assert.True(session.IsHandshakeComplete);
                Assert.True(clientSsl.IsAuthenticated);
            }
        }

        // Regression: SetClientCertificateContext used to dispose+null the shared
        // TlsContext.CredentialsHandle, racing with any concurrent session on the same
        // context. It must instead acquire session-local credentials without touching
        // the shared field. Run several client sessions in parallel against a shared
        // TlsContext, each supplying a distinct cert via SetClientCertificateContext,
        // and verify every server sees the correct client cert.
        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsNotWindows))]
        public async Task SetClientCertificateContext_ConcurrentSessionsOnSharedContext_DoNotRace()
        {
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            const int SessionCount = 4;
            X509Certificate2[] clientCerts = new X509Certificate2[SessionCount];
            for (int i = 0; i < SessionCount; i++)
            {
                clientCerts[i] = CreateSelfSignedServerCert($"tls-session-concurrent-client-{i}.example");
            }
            string?[] observedThumbprints = new string?[SessionCount];

            try
            {
                // Shared TlsContext across all sessions - no client cert baked in.
                using TlsContext sharedCtx = TlsContext.CreateClient(new SslClientAuthenticationOptions
                {
                    TargetHost = serverName,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    AllowTlsResume = false,
                    RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
                });

                Task[] tasks = new Task[SessionCount];
                for (int i = 0; i < SessionCount; i++)
                {
                    int idx = i;
                    tasks[i] = Task.Run(() => RunConcurrentSessionAsync(sharedCtx, serverCert, clientCerts[idx], observedThumbprints, idx));
                }

                await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(60));

                for (int i = 0; i < SessionCount; i++)
                {
                    Assert.Equal(clientCerts[i].Thumbprint, observedThumbprints[i]);
                }
            }
            finally
            {
                for (int i = 0; i < SessionCount; i++)
                {
                    clientCerts[i]?.Dispose();
                }
            }
        }

        private static async Task RunConcurrentSessionAsync(
            TlsContext sharedCtx, X509Certificate2 serverCert, X509Certificate2 clientCert,
            string?[] observedThumbprints, int slot)
        {
            (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
            using (clientStream)
            using (serverStream)
            using (SslStream serverSsl = new SslStream(serverStream, leaveInnerStreamOpen: false))
            {
                Task serverHandshake = serverSsl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificate = serverCert,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    AllowTlsResume = false,
                    ClientCertificateRequired = true,
                    RemoteCertificateValidationCallback = (_, c, _, _) =>
                    {
                        observedThumbprints[slot] = (c as X509Certificate2)?.Thumbprint;
                        return true;
                    },
                });

                using TlsBufferSession session = NewBufferSession(sharedCtx);
                Task clientHandshake = Task.Run(async () =>
                {
                    byte[] netIn = ArrayPool<byte>.Shared.Rent(CipherBufSize);
                    byte[] netOut = ArrayPool<byte>.Shared.Rent(CipherBufSize);
                    int inUsed = 0;
                    try
                    {
                        while (!session.IsHandshakeComplete)
                        {
                            TlsOperationStatus status = session.Handshake(
                                netIn.AsSpan(0, inUsed), netOut, out int consumed, out int produced);
                            if (consumed > 0)
                            {
                                if (consumed < inUsed) Buffer.BlockCopy(netIn, consumed, netIn, 0, inUsed - consumed);
                                inUsed -= consumed;
                            }
                            if (produced > 0)
                            {
                                await clientStream.WriteAsync(netOut.AsMemory(0, produced));
                                await clientStream.FlushAsync();
                            }
                            switch (status)
                            {
                                case TlsOperationStatus.Complete: continue;
                                case TlsOperationStatus.NeedsCertificateValidation:
                                    session.AcceptWithDefaultValidation();
                                    continue;
                                case TlsOperationStatus.CertificateRequested:
                                    session.SetClientCertificateContext(
                                        SslStreamCertificateContext.Create(clientCert, additionalCertificates: null));
                                    continue;
                                case TlsOperationStatus.DestinationTooSmall:
                                    await DrainAsync(session, clientStream, netOut);
                                    continue;
                                case TlsOperationStatus.NeedMoreData:
                                    int r = await clientStream.ReadAsync(netIn.AsMemory(inUsed));
                                    if (r == 0) throw new IOException("EOF during handshake");
                                    inUsed += r;
                                    continue;
                                case TlsOperationStatus.Closed:
                                    throw new IOException("Peer closed during handshake");
                            }
                        }
                    }
                    finally
                    {
                        ArrayPool<byte>.Shared.Return(netIn);
                        ArrayPool<byte>.Shared.Return(netOut);
                    }
                });

                await Task.WhenAll(serverHandshake, clientHandshake).WaitAsync(TimeSpan.FromSeconds(30));
                Assert.True(session.IsHandshakeComplete);
                Assert.True(serverSsl.IsAuthenticated);
            }
        }

        [Fact]
        public void ServerSession_GetClientHelloBytes_BeforeClientHello_Throws()
        {
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions
            {
                ServerCertificate = serverCert,
            });
            using TlsBufferSession session = NewBufferSession(ctx);

            Assert.Throws<InvalidOperationException>(() => GetClientHelloBytesHelper(session));
        }

        // Repro for the socket-replay/peek BIO heap corruption. A socket-bound (fd-mode)
        // server session driven through the deferred-options path (NeedsTlsContext ->
        // SetContext) activates the socket-replay write BIO. Calling Shutdown() on that
        // session makes OpenSSL emit close_notify, which flows through the
        // ManagedSpanBio-only window/spill helpers (BioSetWriteWindow / BioGetWriteResult /
        // BioDrainSpill). On a socket-replay BIO those helpers must be no-ops; if they
        // instead reinterpret the smaller SocketReplayBioCtx as a ManagedSpanBioCtx they
        // write past the end of the allocation and silently corrupt the adjacent heap
        // chunk. glibc then aborts on a later malloc/free ("free(): invalid next size" /
        // "corrupted size vs. prev_size", SIGABRT), taking down the whole test host. That
        // native abort is the only failure this test cares about; managed exceptions are
        // swallowed. The deferred-options path engages the socket-replay BIO regardless of the
        // CaptureClientHello switch, so no switch manipulation is needed here (and would
        // otherwise pollute the parallel suite via the process-global AppContext switch).
        [Fact]
        [PlatformSpecific(TestPlatforms.Linux)]
        public async Task SocketBoundSession_DeferredOptions_ShutdownAcrossConnections_DoesNotCorruptHeap()
        {
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            // One shared bootstrap context (empty options -> defers to NeedsTlsContext) and
            // one real host context, mirroring Kestrel's DirectTls per-listener model.
            using TlsContext bootstrapCtx = TlsContext.CreateServer(new SslServerAuthenticationOptions());
            using TlsContext hostCtx = TlsContext.CreateServer(new SslServerAuthenticationOptions
            {
                ServerCertificate = serverCert,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                ClientCertificateRequired = false,
            });

            // Each Shutdown() performs a fixed out-of-bounds write past a 24-byte calloc'd
            // chunk; a handful of sequential connections is enough for glibc to trip on a
            // subsequent allocation. Use a comfortable margin.
            const int Connections = 32;
            for (int i = 0; i < Connections; i++)
            {
                await RunOneDeferredShutdownConnectionAsync(bootstrapCtx, hostCtx, serverName);
            }
        }

        private static async Task RunOneDeferredShutdownConnectionAsync(TlsContext bootstrapCtx, TlsContext hostCtx, string serverName)
        {
            using Socket listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            listener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            listener.Listen(1);
            int port = ((IPEndPoint)listener.LocalEndPoint!).Port;

            using Socket clientUnderlying = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            Task connect = clientUnderlying.ConnectAsync(IPAddress.Loopback, port);
            using Socket serverSocket = await listener.AcceptAsync();
            await connect;

            serverSocket.Blocking = false;
            SafeSocketHandle serverHandle = serverSocket.SafeHandle;

            using TlsSocketSession session = NewSocketSession(bootstrapCtx, serverHandle);

            using SslStream clientSsl = new SslStream(new NetworkStream(clientUnderlying, ownsSocket: false), leaveInnerStreamOpen: false, TestHelper.AllowAnyServerCertificate);
            Task clientHandshake = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = serverName,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
            });

            Task serverHandshake = Task.Run(async () =>
            {
                while (true)
                {
                    TlsOperationStatus s = session.Handshake();
                    if (s == TlsOperationStatus.Complete)
                    {
                        return;
                    }
                    if (s == TlsOperationStatus.NeedsTlsContext)
                    {
                        session.SetContext(hostCtx);
                        continue;
                    }
                    if (s == TlsOperationStatus.NeedsCertificateValidation)
                    {
                        session.AcceptWithDefaultValidation();
                        continue;
                    }
                    if (s == TlsOperationStatus.NeedMoreData || s == TlsOperationStatus.DestinationTooSmall)
                    {
                        await Task.Delay(5);
                        continue;
                    }
                    throw new InvalidOperationException($"Unexpected handshake status: {s}");
                }
            });

            await Task.WhenAll(clientHandshake, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));
            Assert.True(session.IsHandshakeComplete);

            // Drive close_notify from the server side -- the operation that flows through the
            // window/spill helpers on the socket-replay write BIO.
            TlsOperationStatus shutdownStatus = session.Shutdown();
            GC.KeepAlive(shutdownStatus);

            // Let the client observe EOF so the exchange is well-formed; the result is not
            // asserted (the point of the test is the absence of a native abort).
            try
            {
                byte[] buf = new byte[16];
                await clientSsl.ReadAsync(buf).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
            }
            catch
            {
            }
        }

        // Regression coverage for the socket-bound write-retry contract. When the socket send
        // buffer fills, SSL_write reports WANT_WRITE (surfaced as DestinationTooSmall) and OpenSSL
        // remembers the address of the plaintext buffer it was handed. Managed callers retry with a
        // span over GC-tracked memory that the collector may have relocated in the meantime, so the
        // session enables SSL_MODE_ACCEPT_MOVING_WRITE_BUFFER: a retry must make progress rather
        // than fail with SSL_R_BAD_WRITE_RETRY.
        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsOpenSslSupported))]
        [InlineData(false)]
        [InlineData(true)]
        public async Task SocketBoundSession_WriteRetryWithRelocatedBuffer_Succeeds(bool forceGarbageCollection)
        {
            using X509Certificate2 serverCert = TestCertificates.GetServerCertificate();
            string serverName = serverCert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

            using Socket listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            listener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            listener.Listen(1);
            int port = ((IPEndPoint)listener.LocalEndPoint!).Port;

            using Socket clientUnderlying = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            // Reduce the client's receive buffer so that, once the client stops reading, the server's
            // socket send buffer fills quickly and drives SSL_write into WANT_WRITE.
            clientUnderlying.ReceiveBufferSize = 512;
            Task connect = clientUnderlying.ConnectAsync(IPAddress.Loopback, port);
            using Socket serverSocket = await listener.AcceptAsync();
            await connect;

            serverSocket.Blocking = false;
            serverSocket.SendBufferSize = 512;
            SafeSocketHandle serverHandle = serverSocket.SafeHandle;

            using TlsContext ctx = TlsContext.CreateServer(new SslServerAuthenticationOptions
            {
                ServerCertificate = serverCert,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                ClientCertificateRequired = false,
            });
            using TlsSocketSession session = NewSocketSession(ctx, serverHandle);

            using SslStream clientSsl = new SslStream(new NetworkStream(clientUnderlying, ownsSocket: false), leaveInnerStreamOpen: false, TestHelper.AllowAnyServerCertificate);
            Task clientHandshake = clientSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = serverName,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
            });

            Task serverHandshake = Task.Run(async () =>
            {
                while (true)
                {
                    TlsOperationStatus s = session.Handshake();
                    if (s == TlsOperationStatus.Complete)
                    {
                        return;
                    }
                    if (s == TlsOperationStatus.NeedsCertificateValidation)
                    {
                        session.AcceptWithDefaultValidation();
                        continue;
                    }
                    if (s == TlsOperationStatus.NeedMoreData || s == TlsOperationStatus.DestinationTooSmall)
                    {
                        await Task.Delay(5);
                        continue;
                    }
                    throw new InvalidOperationException($"Unexpected handshake status: {s}");
                }
            });

            await Task.WhenAll(clientHandshake, serverHandshake).WaitAsync(TimeSpan.FromSeconds(30));
            Assert.True(session.IsHandshakeComplete);

            // The client deliberately stops reading now. Encrypt-and-send a chunk repeatedly until the
            // socket send buffer is full and SSL_write reports WANT_WRITE (DestinationTooSmall). At that
            // point OpenSSL has stashed the address of 'chunk' as its pending write buffer. The chunk is
            // small enough to live on the SOH so that a compacting collection can relocate it.
            byte[] chunk = new byte[4096];
            new Random(42).NextBytes(chunk);

            TlsOperationStatus status;
            int guard = 0;
            while ((status = session.Write(chunk, out _)) == TlsOperationStatus.Complete)
            {
                Assert.True(++guard < 20000, "Socket send buffer never filled; could not induce WANT_WRITE.");
            }
            Assert.Equal(TlsOperationStatus.DestinationTooSmall, status);

            byte[] retryBuffer;
            if (forceGarbageCollection)
            {
                // Let the GC relocate the very array the pending write was issued from - the situation a
                // correct caller cannot avoid, since it has no way to keep a span's memory pinned across
                // two separate calls.
                retryBuffer = chunk;
                for (int i = 0; i < 3; i++)
                {
                    for (int j = 0; j < 200; j++)
                    {
                        GC.KeepAlive(new byte[4096]);
                    }
                    GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
                    GC.WaitForPendingFinalizers();
                }
            }
            else
            {
                // Deterministically different address, same content.
                retryBuffer = (byte[])chunk.Clone();
                Assert.NotSame(chunk, retryBuffer);
            }

            // Drain on the client so the server's send buffer empties and the retried write can complete.
            using CancellationTokenSource drainCts = new CancellationTokenSource();
            Task drain = Task.Run(async () =>
            {
                byte[] sink = new byte[16 * 1024];
                try
                {
                    while (await clientSsl.ReadAsync(sink, drainCts.Token) > 0)
                    {
                    }
                }
                catch (OperationCanceledException)
                {
                }
                catch (IOException)
                {
                }
            });

            try
            {
                Stopwatch sw = Stopwatch.StartNew();
                while ((status = session.Write(retryBuffer, out _)) == TlsOperationStatus.DestinationTooSmall)
                {
                    Assert.True(sw.Elapsed < TimeSpan.FromSeconds(30), "Retried write never completed.");
                    await Task.Delay(10);
                }

                Assert.Equal(TlsOperationStatus.Complete, status);
            }
            finally
            {
                drainCts.Cancel();
                await drain;
            }
        }
    }
}
