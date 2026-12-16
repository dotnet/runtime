// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Reflection;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;

using Xunit;

namespace System.Net.Security.Tests
{
    using Configuration = System.Net.Test.Common.Configuration;

    public class SslStreamDisposeTest
    {
        [Fact]
        public async Task DisposeAsync_NotConnected_ClosesStream()
        {
            bool disposed = false;
            var stream = new SslStream(new DelegateStream(disposeFunc: _ => disposed = true, canReadFunc: () => true, canWriteFunc: () => true), false, delegate { return true; });

            Assert.False(disposed);
            await stream.DisposeAsync();
            Assert.True(disposed);
        }

        [Fact]
        public async Task DisposeAsync_Connected_ClosesStream()
        {
            (Stream stream1, Stream stream2) = TestHelper.GetConnectedStreams();
            var trackingStream1 = new CallTrackingStream(stream1);
            var trackingStream2 = new CallTrackingStream(stream2);

            var clientStream = new SslStream(trackingStream1, false, delegate { return true; });
            var serverStream = new SslStream(trackingStream2, false, delegate { return true; });

            using (X509Certificate2 certificate = Configuration.Certificates.GetServerCertificate())
            {
                await TestConfiguration.WhenAllOrAnyFailedWithTimeout(
                    clientStream.AuthenticateAsClientAsync(certificate.GetNameInfo(X509NameType.SimpleName, false)),
                    serverStream.AuthenticateAsServerAsync(certificate));
            }

            Assert.Equal(0, trackingStream1.TimesCalled(nameof(Stream.DisposeAsync)));
            await clientStream.DisposeAsync();
            Assert.NotEqual(0, trackingStream1.TimesCalled(nameof(Stream.DisposeAsync)));

            Assert.Equal(0, trackingStream2.TimesCalled(nameof(Stream.DisposeAsync)));
            await serverStream.DisposeAsync();
            Assert.NotEqual(0, trackingStream2.TimesCalled(nameof(Stream.DisposeAsync)));
        }

        [Theory]
        [InlineData(false, false, false)]
        [InlineData(false, false, true)]
        [InlineData(false, true, false)]
        [InlineData(false, true, true)]
        [InlineData(true, false, false)]
        [InlineData(true, false, true)]
        [InlineData(true, true, false)]
        [InlineData(true, true, true)]
        public async Task Dispose_Authenticated_SendsCloseNotify(bool disposeAsync, bool disposeServer, bool useSocket)
        {
            (Stream clientTransport, Stream serverTransport) = useSocket ?
                TestHelper.GetConnectedTcpStreams() : TestHelper.GetConnectedStreams();
            using (clientTransport)
            using (serverTransport)
            using (X509Certificate2 certificate = Configuration.Certificates.GetServerCertificate())
            {
                var client = new SslStream(clientTransport, false, delegate { return true; });
                var server = new SslStream(serverTransport);
                SslStream sender = disposeServer ? server : client;
                SslStream receiver = disposeServer ? client : server;
                Stream senderTransport = disposeServer ? serverTransport : clientTransport;
                bool senderDisposalAttempted = false;

                try
                {
                    await AuthenticateAsync(client, server, certificate);
                    await sender.WriteAsync(new byte[] { 42 });
                    senderDisposalAttempted = true;
                    if (disposeAsync)
                    {
                        await sender.DisposeAsync();
                    }
                    else
                    {
                        sender.Dispose();
                    }

                    Assert.False(senderTransport.CanWrite);

                    byte[] buffer = new byte[1];
                    Assert.Equal(1, await receiver.ReadAsync(buffer).AsTask().WaitAsync(TestConfiguration.PassingTestTimeout));
                    Assert.Equal(42, buffer[0]);
                    Assert.Equal(0, await receiver.ReadAsync(buffer).AsTask().WaitAsync(TestConfiguration.PassingTestTimeout));
                    Assert.Equal(0, await receiver.ReadAsync(buffer).AsTask().WaitAsync(TestConfiguration.PassingTestTimeout));
                }
                finally
                {
                    if (!senderDisposalAttempted)
                    {
                        sender.Dispose();
                    }
                    receiver.Dispose();
                }
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Dispose_AfterShutdown_DoesNotWriteAgain(bool disposeAsync)
        {
            (Stream clientTransport, Stream serverTransport) = TestHelper.GetConnectedStreams();
            using (clientTransport)
            using (serverTransport)
            using (var controlledTransport = new ControlledWriteStream(clientTransport))
            using (var client = new SslStream(controlledTransport, false, delegate { return true; }))
            using (var server = new SslStream(serverTransport))
            using (X509Certificate2 certificate = Configuration.Certificates.GetServerCertificate())
            {
                await AuthenticateAsync(client, server, certificate, ControlledWriteProtocols);
                await client.ShutdownAsync();
                controlledTransport.ControlWrites = true;

                if (disposeAsync)
                {
                    await client.DisposeAsync();
                    await client.DisposeAsync();
                }
                else
                {
                    client.Dispose();
                    client.Dispose();
                }

                Assert.Equal(0, controlledTransport.WriteCount);
                Assert.True(controlledTransport.Disposed);
            }
        }

        [ConditionalFact(typeof(SslStreamDisposeTest), nameof(IsAppleNetworkFrameworkEnabled))]
        public async Task ShutdownAsync_PreservesPendingRead()
        {
            (Stream clientTransport, Stream serverTransport) = TestHelper.GetConnectedStreams();
            using (clientTransport)
            using (serverTransport)
            using (var client = new SslStream(clientTransport, false, delegate { return true; }))
            using (var server = new SslStream(serverTransport))
            using (X509Certificate2 certificate = Configuration.Certificates.GetServerCertificate())
            {
                await AuthenticateAsync(client, server, certificate);

                byte[] buffer = new byte[1];
                Task<int> pendingRead = client.ReadAsync(buffer).AsTask();
                await client.ShutdownAsync().WaitAsync(TestConfiguration.PassingTestTimeout);
                await server.WriteAsync(new byte[] { 42 });
                await server.ShutdownAsync().WaitAsync(TestConfiguration.PassingTestTimeout);

                Assert.Equal(1, await pendingRead.WaitAsync(TestConfiguration.PassingTestTimeout));
                Assert.Equal(42, buffer[0]);
                Assert.Equal(0, await client.ReadAsync(buffer).AsTask().WaitAsync(TestConfiguration.PassingTestTimeout));
            }
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task Dispose_ShutdownWriteFails_StillDisposesInnerStream(bool disposeAsync, bool timeout)
        {
            (Stream clientTransport, Stream serverTransport) = TestHelper.GetConnectedStreams();
            using (clientTransport)
            using (serverTransport)
            using (var controlledTransport = new ControlledWriteStream(clientTransport))
            using (var client = new SslStream(controlledTransport, false, delegate { return true; }))
            using (var server = new SslStream(serverTransport))
            using (X509Certificate2 certificate = Configuration.Certificates.GetServerCertificate())
            {
                await AuthenticateAsync(client, server, certificate, ControlledWriteProtocols);
                controlledTransport.ControlWrites = true;
                controlledTransport.WriteError = timeout ?
                    new TimeoutException("The transport write timed out.") :
                    new IOException("The transport write failed.");

                if (disposeAsync)
                {
                    await client.DisposeAsync();
                }
                else
                {
                    client.Dispose();
                }

                Assert.Equal(1, controlledTransport.WriteCount);
                Assert.True(controlledTransport.Disposed);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Dispose_ShutdownWriteHasUnexpectedFailure_Propagates(bool disposeAsync)
        {
            (Stream clientTransport, Stream serverTransport) = TestHelper.GetConnectedStreams();
            using (clientTransport)
            using (serverTransport)
            using (var controlledTransport = new ControlledWriteStream(clientTransport))
            using (var client = new SslStream(controlledTransport, false, delegate { return true; }))
            using (var server = new SslStream(serverTransport))
            using (X509Certificate2 certificate = Configuration.Certificates.GetServerCertificate())
            {
                await AuthenticateAsync(client, server, certificate, ControlledWriteProtocols);
                controlledTransport.ControlWrites = true;
                controlledTransport.WriteError = new FormatException("Unexpected write failure.");

                if (disposeAsync)
                {
                    await Assert.ThrowsAsync<FormatException>(() => client.DisposeAsync().AsTask());
                }
                else
                {
                    Assert.Throws<FormatException>(() => client.Dispose());
                }

                Assert.True(controlledTransport.Disposed);
                await client.DisposeAsync();
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Dispose_WaitsForCloseNotifyWriteBeforeClosingInnerStream(bool disposeAsync)
        {
            (Stream clientTransport, Stream serverTransport) = TestHelper.GetConnectedStreams();
            using (clientTransport)
            using (serverTransport)
            using (var controlledTransport = new ControlledWriteStream(clientTransport))
            using (var client = new SslStream(controlledTransport, false, delegate { return true; }))
            using (var server = new SslStream(serverTransport))
            using (X509Certificate2 certificate = Configuration.Certificates.GetServerCertificate())
            {
                await AuthenticateAsync(client, server, certificate, ControlledWriteProtocols);
                controlledTransport.ControlWrites = true;
                controlledTransport.BlockWrites = true;

                Task disposeTask = StartDispose(client, disposeAsync);
                try
                {
                    await controlledTransport.WriteStarted.Task.WaitAsync(TestConfiguration.PassingTestTimeout);
                    Assert.False(disposeTask.IsCompleted);
                    Assert.False(controlledTransport.Disposed);
                }
                finally
                {
                    controlledTransport.AllowWrite.TrySetResult();
                }

                await disposeTask.WaitAsync(TestConfiguration.PassingTestTimeout);
                Assert.Equal(1, controlledTransport.WriteCount);
                Assert.True(controlledTransport.Disposed);
                Assert.Equal(0, await server.ReadAsync(new byte[1]).AsTask().WaitAsync(TestConfiguration.PassingTestTimeout));
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Dispose_LeaveInnerStreamOpen_DoesNotStartCloseNotifyWrite(bool disposeAsync)
        {
            (Stream clientTransport, Stream serverTransport) = TestHelper.GetConnectedStreams();
            using (clientTransport)
            using (serverTransport)
            using (var controlledTransport = new ControlledWriteStream(clientTransport))
            using (var client = new SslStream(controlledTransport, true, delegate { return true; }))
            using (var server = new SslStream(serverTransport))
            using (X509Certificate2 certificate = Configuration.Certificates.GetServerCertificate())
            {
                await AuthenticateAsync(client, server, certificate, ControlledWriteProtocols);
                controlledTransport.ControlWrites = true;
                await StartDispose(client, disposeAsync).WaitAsync(TestConfiguration.PassingTestTimeout);
                Assert.False(controlledTransport.Disposed);
                Assert.Equal(0, controlledTransport.WriteCount);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Dispose_BlockedCloseNotifyWrite_ClosesInnerStream(bool disposeAsync)
        {
            (Stream clientTransport, Stream serverTransport) = TestHelper.GetConnectedStreams();
            using (clientTransport)
            using (serverTransport)
            using (var controlledTransport = new ControlledWriteStream(clientTransport))
            using (var client = new SslStream(controlledTransport, false, delegate { return true; }))
            using (var server = new SslStream(serverTransport))
            using (X509Certificate2 certificate = Configuration.Certificates.GetServerCertificate())
            {
                await AuthenticateAsync(client, server, certificate, ControlledWriteProtocols);
                controlledTransport.ControlWrites = true;
                controlledTransport.BlockWrites = true;

                Task disposeTask = StartDispose(client, disposeAsync);
                try
                {
                    await controlledTransport.WriteStarted.Task.WaitAsync(TestConfiguration.PassingTestTimeout);
                    await disposeTask.WaitAsync(TestConfiguration.PassingTestTimeout);

                    Assert.True(controlledTransport.Disposed);
                    Assert.Equal(1, controlledTransport.WriteCount);
                    Assert.False(controlledTransport.BlockedWriteCompleted.Task.IsCompleted);
                }
                finally
                {
                    controlledTransport.AllowWrite.TrySetResult();
                }

                await controlledTransport.BlockedWriteCompleted.Task.WaitAsync(TestConfiguration.PassingTestTimeout);
            }
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task DisposeAsync_ConcurrentDisposal_WaitsForCompletion(bool firstDisposeAsync, bool failDispose)
        {
            (Stream clientTransport, Stream serverTransport) = TestHelper.GetConnectedStreams();
            using (clientTransport)
            using (serverTransport)
            using (var controlledTransport = new ControlledWriteStream(clientTransport))
            using (var client = new SslStream(controlledTransport, false, delegate { return true; }))
            using (var server = new SslStream(serverTransport))
            using (X509Certificate2 certificate = Configuration.Certificates.GetServerCertificate())
            {
                await AuthenticateAsync(client, server, certificate, ControlledWriteProtocols);
                controlledTransport.ControlWrites = true;
                controlledTransport.BlockWrites = true;
                controlledTransport.WriteError = failDispose ? new FormatException("Unexpected write failure.") : null;

                Task first = StartDispose(client, firstDisposeAsync);
                Task second;
                try
                {
                    await controlledTransport.WriteStarted.Task.WaitAsync(TestConfiguration.PassingTestTimeout);
                    second = client.DisposeAsync().AsTask();
                    Assert.False(second.IsCompleted);
                    Assert.False(controlledTransport.Disposed);
                }
                finally
                {
                    controlledTransport.AllowWrite.TrySetResult();
                    if (failDispose)
                    {
                        await Assert.ThrowsAsync<FormatException>(() => first.WaitAsync(TestConfiguration.PassingTestTimeout));
                    }
                    else
                    {
                        await first.WaitAsync(TestConfiguration.PassingTestTimeout);
                    }
                }

                if (failDispose)
                {
                    await Assert.ThrowsAsync<FormatException>(() => second.WaitAsync(TestConfiguration.PassingTestTimeout));
                }
                else
                {
                    await second.WaitAsync(TestConfiguration.PassingTestTimeout);
                }
                Assert.True(controlledTransport.Disposed);
                Assert.Equal(1, controlledTransport.WriteCount);
                await client.DisposeAsync();
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Dispose_PendingWrite_DoesNotWriteCloseNotify(bool disposeAsync)
        {
            (Stream clientTransport, Stream serverTransport) = TestHelper.GetConnectedStreams();
            using (clientTransport)
            using (serverTransport)
            using (var controlledTransport = new ControlledWriteStream(clientTransport))
            using (var client = new SslStream(controlledTransport, false, delegate { return true; }))
            using (var server = new SslStream(serverTransport))
            using (X509Certificate2 certificate = Configuration.Certificates.GetServerCertificate())
            {
                await AuthenticateAsync(client, server, certificate, ControlledWriteProtocols);
                controlledTransport.ControlWrites = true;
                controlledTransport.BlockWrites = true;
                Task writeTask = Task.Run(async () => await client.WriteAsync(new byte[] { 42 }));
                Task disposeTask;

                try
                {
                    await controlledTransport.WriteStarted.Task.WaitAsync(TestConfiguration.PassingTestTimeout);
                    await Assert.ThrowsAsync<NotSupportedException>(() => client.ShutdownAsync())
                        .WaitAsync(TestConfiguration.PassingTestTimeout);
                    disposeTask = StartDispose(client, disposeAsync);
                    Assert.True(SpinWait.SpinUntil(() => !client.IsAuthenticated, TestConfiguration.PassingTestTimeout));
                    Assert.Equal(1, controlledTransport.WriteCount);
                }
                finally
                {
                    controlledTransport.AllowWrite.TrySetResult();
                }

                await disposeTask.WaitAsync(TestConfiguration.PassingTestTimeout);
                Assert.True(controlledTransport.Disposed);
                Exception? error = await Record.ExceptionAsync(() => writeTask.WaitAsync(TestConfiguration.PassingTestTimeout));
                Assert.True(error is null or IOException, error?.ToString());
            }
        }

        [ConditionalTheory(typeof(SslStreamDisposeTest), nameof(IsAppleNetworkFrameworkEnabled))]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Dispose_PendingNetworkFrameworkWrite_CompletesSafely(bool disposeAsync)
        {
            (Stream clientTransport, Stream serverTransport) = TestHelper.GetConnectedStreams();
            using (clientTransport)
            using (serverTransport)
            using (var controlledTransport = new ControlledWriteStream(clientTransport))
            using (var client = new SslStream(controlledTransport, false, delegate { return true; }))
            using (var server = new SslStream(serverTransport))
            using (X509Certificate2 certificate = Configuration.Certificates.GetServerCertificate())
            {
                await AuthenticateAsync(client, server, certificate);
                controlledTransport.ControlWrites = true;
                controlledTransport.BlockWrites = true;
                Task writeTask = Task.Run(async () => await client.WriteAsync(new byte[] { 42 }));
                Task disposeTask;

                try
                {
                    await controlledTransport.WriteStarted.Task.WaitAsync(TestConfiguration.PassingTestTimeout);
                    disposeTask = StartDispose(client, disposeAsync);
                    Assert.True(SpinWait.SpinUntil(() => !client.IsAuthenticated, TestConfiguration.PassingTestTimeout));
                }
                finally
                {
                    controlledTransport.AllowWrite.TrySetResult();
                }

                await disposeTask.WaitAsync(TestConfiguration.PassingTestTimeout);
                Exception? error = await Record.ExceptionAsync(() => writeTask.WaitAsync(TestConfiguration.PassingTestTimeout));
                Assert.True(error is null or IOException, error?.ToString());
                Assert.True(controlledTransport.Disposed);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Dispose_PendingRead_DoesNotReturnEndOfStream(bool disposeAsync)
        {
            (Stream clientTransport, Stream serverTransport) = TestHelper.GetConnectedStreams();
            using (clientTransport)
            using (serverTransport)
            using (var client = new SslStream(clientTransport, leaveInnerStreamOpen: true, delegate { return true; }))
            using (var server = new SslStream(serverTransport, leaveInnerStreamOpen: true))
            using (X509Certificate2 certificate = Configuration.Certificates.GetServerCertificate())
            {
                await AuthenticateAsync(client, server, certificate);
                Task<int> pendingRead = client.ReadAsync(new byte[1]).AsTask();
                Assert.False(pendingRead.IsCompleted);

                if (disposeAsync)
                {
                    await client.DisposeAsync();
                }
                else
                {
                    client.Dispose();
                }

                await server.ShutdownAsync().WaitAsync(TestConfiguration.PassingTestTimeout);
                IOException error = await Assert.ThrowsAsync<IOException>(() => pendingRead.WaitAsync(TestConfiguration.PassingTestTimeout));
                Assert.IsType<ObjectDisposedException>(error.InnerException);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Dispose_PendingAuthentication_ReturnsReadBuffer(bool disposeAsync)
        {
            (Stream clientTransport, Stream serverTransport) = TestHelper.GetConnectedStreams();
            using (clientTransport)
            using (serverTransport)
            using (var cancellation = new CancellationTokenSource())
            using (var client = new SslStream(DelegateDelegatingStream.NopDispose(clientTransport), false, delegate { return true; }))
            {
                var options = new SslClientAuthenticationOptions
                {
                    TargetHost = "localhost",
                    EnabledSslProtocols = ControlledWriteProtocols
                };
                Task authentication = client.AuthenticateAsClientAsync(options, cancellation.Token);
                Assert.False(authentication.IsCompleted);
                Assert.True(HasRentedReadBuffer(client));

                if (disposeAsync)
                {
                    await client.DisposeAsync();
                }
                else
                {
                    client.Dispose();
                }

                cancellation.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => authentication.WaitAsync(TestConfiguration.PassingTestTimeout));
                Assert.False(HasRentedReadBuffer(client));
            }
        }

        [DynamicDependency(DynamicallyAccessedMemberTypes.NonPublicFields, typeof(SslStream))]
        [DynamicDependency(DynamicallyAccessedMemberTypes.PublicProperties, "System.Net.Security.SslStream+SslBuffer", "System.Net.Security")]
        internal static bool HasRentedReadBuffer(SslStream stream)
        {
            FieldInfo field = typeof(SslStream).GetField("_buffer", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(field);
            object buffer = field.GetValue(stream);
            Assert.NotNull(buffer);
            PropertyInfo property = buffer.GetType().GetProperty("IsValid", BindingFlags.Instance | BindingFlags.Public);
            Assert.NotNull(property);
            return (bool)property.GetValue(buffer);
        }

        private static Task StartDispose(SslStream stream, bool disposeAsync) =>
            Task.Run(async () =>
            {
                if (disposeAsync)
                {
                    await stream.DisposeAsync();
                }
                else
                {
                    stream.Dispose();
                }
            });

        // Network.framework handles writes on a native callback, so use SecureTransport for controlled-write tests.
        private static SslProtocols ControlledWriteProtocols =>
            PlatformDetection.IsApplePlatform && PlatformDetection.IsNetworkFrameworkEnabled() ? SslProtocols.Tls12 : SslProtocols.None;

        public static bool IsAppleNetworkFrameworkEnabled =>
            PlatformDetection.IsApplePlatform && PlatformDetection.IsNetworkFrameworkEnabled();

        private static async Task AuthenticateAsync(SslStream client, SslStream server, X509Certificate2 certificate, SslProtocols protocols = SslProtocols.None)
        {
            await TestConfiguration.WhenAllOrAnyFailedWithTimeout(
                client.AuthenticateAsClientAsync(certificate.GetNameInfo(X509NameType.SimpleName, false), null, protocols, checkCertificateRevocation: false),
                server.AuthenticateAsServerAsync(certificate, clientCertificateRequired: false, protocols, checkCertificateRevocation: false));

            // Drain preceding post-handshake records before closing a TCP transport.
            await server.WriteAsync(new byte[] { 42 });
            byte[] buffer = new byte[1];
            Assert.Equal(1, await client.ReadAsync(buffer).AsTask().WaitAsync(TestConfiguration.PassingTestTimeout));
            Assert.Equal(42, buffer[0]);
        }

        private sealed class ControlledWriteStream : DelegatingStream
        {
            private int _writeCount;
            private bool _disposed;

            public ControlledWriteStream(Stream innerStream) : base(innerStream) { }

            public bool ControlWrites { get; set; }
            public bool BlockWrites { get; set; }
            public Exception? WriteError { get; set; }
            public int WriteCount => Volatile.Read(ref _writeCount);
            public bool Disposed => Volatile.Read(ref _disposed);
            public TaskCompletionSource WriteStarted { get; } = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            public TaskCompletionSource BlockedWriteCompleted { get; } = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            public TaskCompletionSource AllowWrite { get; } = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            public override void Write(ReadOnlySpan<byte> buffer)
            {
                if (ControlWrites)
                {
                    StartWrite();
                    if (BlockWrites)
                    {
                        try
                        {
                            AllowWrite.Task.GetAwaiter().GetResult();
                            ThrowIfWriteFails();
                            base.Write(buffer);
                            return;
                        }
                        finally
                        {
                            BlockedWriteCompleted.TrySetResult();
                        }
                    }
                    ThrowIfWriteFails();
                }

                base.Write(buffer);
            }

            public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
            {
                if (ControlWrites)
                {
                    StartWrite();
                    if (BlockWrites)
                    {
                        try
                        {
                            await AllowWrite.Task.WaitAsync(cancellationToken);
                            ThrowIfWriteFails();
                            await base.WriteAsync(buffer, cancellationToken);
                            return;
                        }
                        finally
                        {
                            BlockedWriteCompleted.TrySetResult();
                        }
                    }
                    ThrowIfWriteFails();
                }

                await base.WriteAsync(buffer, cancellationToken);
            }

            private void StartWrite()
            {
                Interlocked.Increment(ref _writeCount);
                WriteStarted.TrySetResult();
            }

            private void ThrowIfWriteFails()
            {
                if (WriteError is Exception error)
                {
                    throw error;
                }
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    Volatile.Write(ref _disposed, true);
                }

                base.Dispose(disposing);
            }

            public override ValueTask DisposeAsync()
            {
                Volatile.Write(ref _disposed, true);
                return base.DisposeAsync();
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task Dispose_PendingReadAsync_ThrowsODE(bool bufferedRead)
        {
            using CancellationTokenSource cts = new CancellationTokenSource();
            cts.CancelAfter(TestConfiguration.PassingTestTimeout);


            (SslStream client, SslStream server) = TestHelper.GetConnectedSslStreams(leaveInnerStreamOpen: true);
            using (client)
            using (server)
            using (X509Certificate2 serverCertificate = Configuration.Certificates.GetServerCertificate())
            using (X509Certificate2 clientCertificate = Configuration.Certificates.GetClientCertificate())
            {
                SslClientAuthenticationOptions clientOptions = new SslClientAuthenticationOptions()
                {
                    TargetHost = Guid.NewGuid().ToString("N"),
                };
                clientOptions.RemoteCertificateValidationCallback = (sender, certificate, chain, sslPolicyErrors) => true;

                SslServerAuthenticationOptions serverOptions = new SslServerAuthenticationOptions()
                {
                    ServerCertificate = serverCertificate,
                };

                await TestConfiguration.WhenAllOrAnyFailedWithTimeout(
                                client.AuthenticateAsClientAsync(clientOptions, default),
                                server.AuthenticateAsServerAsync(serverOptions, default));

                await TestHelper.PingPong(client, server, cts.Token);

                await server.WriteAsync("PINGPONG"u8.ToArray(), cts.Token);
                var readBuffer = new byte[1024];

                Task<int>? task = null;
                if (bufferedRead)
                {
                    // This will read everything into internal buffer. Following ReadAsync will not need IO.
                    task = client.ReadAsync(readBuffer, 0, 4, cts.Token);
                    int readLength = await task.ConfigureAwait(false);
                    client.Dispose();
                    Assert.Equal(4, readLength);
                }
                else
                {
                    client.Dispose();
                }

                await Assert.ThrowsAnyAsync<ObjectDisposedException>(() => client.ReadAsync(readBuffer, cts.Token).AsTask());
            }
        }

        [Fact]
        [OuterLoop("Computationally expensive")]
        public async Task Dispose_ParallelWithHandshake_ThrowsODE()
        {
            using CancellationTokenSource cts = new CancellationTokenSource();
            cts.CancelAfter(TestConfiguration.PassingTestTimeout);

            await Parallel.ForEachAsync(System.Linq.Enumerable.Range(0, 10000), cts.Token, async (i, token) =>
            {
                (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();

                using SslStream client = new SslStream(clientStream);
                using SslStream server = new SslStream(serverStream);
                using X509Certificate2 serverCertificate = Configuration.Certificates.GetServerCertificate();
                using X509Certificate2 clientCertificate = Configuration.Certificates.GetClientCertificate();

                SslClientAuthenticationOptions clientOptions = new SslClientAuthenticationOptions()
                {
                    TargetHost = Guid.NewGuid().ToString("N"),
                    RemoteCertificateValidationCallback = (sender, certificate, chain, sslPolicyErrors) => true,
                };

                SslServerAuthenticationOptions serverOptions = new SslServerAuthenticationOptions()
                {
                    ServerCertificate = serverCertificate,
                };

                var clientTask = Task.Run(() => client.AuthenticateAsClientAsync(clientOptions, cts.Token));
                var serverTask = Task.Run(() => server.AuthenticateAsServerAsync(serverOptions, cts.Token));

                // Dispose the instances while the handshake is in progress.
                client.Dispose();
                server.Dispose();

                await ValidateExceptionAsync(clientTask);
                await ValidateExceptionAsync(serverTask);
            });

            static async Task ValidateExceptionAsync(Task task)
            {
                try
                {
                    await task;
                }
                catch (InvalidOperationException ex) when (ex.StackTrace is null ||
                    ex.StackTrace.Contains("System.IO.ConnectedStreams") ||
                    ex.StackTrace.Contains("System.IO.StreamBuffer.TryWriteToBuffer") ||
                    ex.StackTrace.Contains("System.IO.StreamBuffer.WriteAsync"))
                {
                    // Writing to a disposed ConnectedStream (test only, does not happen with NetworkStream)
                    return;
                }
                catch (Exception ex) when (ex
                    is ObjectDisposedException // disposed locally
                    or IOException // disposed remotely (received unexpected EOF)
                    or AuthenticationException) // disposed wrapped in AuthenticationException or error from platform library
                {
                    // expected
                    return;
                }
            }
        }
    }
}
