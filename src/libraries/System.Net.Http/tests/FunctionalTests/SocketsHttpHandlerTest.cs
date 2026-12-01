// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Net.Http.Headers;
using System.Net.Quic;
using System.Net.Security;
using System.Net.Sockets;
using System.Net.Test.Common;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.DotNet.RemoteExecutor;
using Microsoft.DotNet.XUnitExtensions;
using Xunit;
using Xunit.Abstractions;

namespace System.Net.Http.Functional.Tests
{
    using Configuration = System.Net.Test.Common.Configuration;

    public class CertificateSetup : IDisposable
    {
        public X509Certificate2 ServerCert => _pkiHolder.EndEntity;
        public X509Certificate2Collection ServerChain => _pkiHolder.IssuerChain;

        private readonly Configuration.Certificates.PkiHolder _pkiHolder;

        public CertificateSetup()
        {
            _pkiHolder = Configuration.Certificates.GenerateCertificates("localhost", nameof(HttpClientHandlerTestBase), longChain: true);
        }

        public SslStreamCertificateContext CreateSslStreamCertificateContext() => _pkiHolder.CreateSslStreamCertificateContext();

        public void Dispose()
        {
            _pkiHolder.Dispose();
        }
    }

    public sealed class SocketsHttpHandler_HttpClientHandler_Asynchrony_Test_Http11 : SocketsHttpHandler_HttpClientHandler_Asynchrony_Test
    {
        public SocketsHttpHandler_HttpClientHandler_Asynchrony_Test_Http11(ITestOutputHelper output) : base(output) { }

        [OuterLoop("Relies on finalization")]
        [Fact]
        public async Task ReadAheadTaskOnScavenge_ExceptionsAreObserved()
        {
            bool seenUnobservedExceptions = false;

            EventHandler<UnobservedTaskExceptionEventArgs> eventHandler = (_, e) =>
            {
                if (e.Exception.InnerException?.Message == nameof(ReadAheadTaskOnScavenge_ExceptionsAreObserved))
                {
                    seenUnobservedExceptions = true;
                }
            };

            TaskScheduler.UnobservedTaskException += eventHandler;
            try
            {
                for (int i = 0; i < 3; i++)
                {
                    await MakeARequestWithoutDisposingTheHandlerAsync();
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    await Task.Delay(1000);
                }
            }
            finally
            {
                TaskScheduler.UnobservedTaskException -= eventHandler;
            }

            Assert.False(seenUnobservedExceptions);

            static async Task MakeARequestWithoutDisposingTheHandlerAsync()
            {
                var cts = new CancellationTokenSource();
                var requestCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

                var handler = new SocketsHttpHandler();
                handler.ConnectCallback = async (_, _) =>
                {
                    cts.Cancel();
                    await requestCompleted.Task;

                    Task completedWhenFinalized = new SetOnFinalized().CompletedWhenFinalized.Task;

                    return new DelegateDelegatingStream(Stream.Null)
                    {
                        ReadAsyncMemoryFunc = async (_, _) =>
                        {
                            await completedWhenFinalized.WaitAsync(TestHelper.PassingTestTimeout);

                            throw new Exception(nameof(ReadAheadTaskOnScavenge_ExceptionsAreObserved));
                        }
                    };
                };

                handler.PooledConnectionIdleTimeout = TimeSpan.FromSeconds(1);

                var client = new HttpClient(handler);

                await Assert.ThrowsAsync<TaskCanceledException>(() => client.GetStringAsync("http://foo", cts.Token));

                requestCompleted.SetResult();
            }
        }
    }

    public sealed class SocketsHttpHandler_HttpClientHandler_Asynchrony_Test_Http2 : SocketsHttpHandler_HttpClientHandler_Asynchrony_Test
    {
        public SocketsHttpHandler_HttpClientHandler_Asynchrony_Test_Http2(ITestOutputHelper output) : base(output) { }
        protected override Version UseVersion => HttpVersion.Version20;
    }

    [ConditionalClass(typeof(HttpClientHandlerTestBase), nameof(IsHttp3Supported))]
    public sealed class SocketsHttpHandler_HttpClientHandler_Asynchrony_Test_Http3 : SocketsHttpHandler_HttpClientHandler_Asynchrony_Test
    {
        public SocketsHttpHandler_HttpClientHandler_Asynchrony_Test_Http3(ITestOutputHelper output) : base(output) { }
        protected override Version UseVersion => HttpVersion.Version30;
    }

    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.IsNotBrowser))]
    public abstract class SocketsHttpHandler_HttpClientHandler_Asynchrony_Test : HttpClientHandler_Asynchrony_Test
    {
        public SocketsHttpHandler_HttpClientHandler_Asynchrony_Test(ITestOutputHelper output) : base(output) { }

        [Fact]
        public async Task ReadAheadTaskOnConnectionReuse_ExceptionsAreObserved()
        {
            bool seenUnobservedExceptions = false;

            EventHandler<UnobservedTaskExceptionEventArgs> eventHandler = (_, e) =>
            {
                if (e.Exception.InnerException?.Message == nameof(ReadAheadTaskOnConnectionReuse_ExceptionsAreObserved))
                {
                    _output.WriteLine(e.Exception.ToString());
                    seenUnobservedExceptions = true;
                }
            };

            TaskScheduler.UnobservedTaskException += eventHandler;
            try
            {
                const string FirstResponse = "HTTP/1.1 200 OK\r\nContent-Length: 3\r\n\r\nfoo";
                int firstResponseOffset = 0;

                TaskCompletionSource firstWriteCompleted = new(TaskCreationOptions.RunContinuationsAsynchronously);

                using var client = new HttpClient(new SocketsHttpHandler
                {
                    PooledConnectionIdleTimeout = Timeout.InfiniteTimeSpan,
                    ConnectCallback = (_, _) =>
                    {
                        return ValueTask.FromResult<Stream>(new DelegateDelegatingStream(Stream.Null)
                        {
                            ReadAsyncMemoryFunc = async (buffer, ct) =>
                            {
                                if (firstResponseOffset < FirstResponse.Length)
                                {
                                    await firstWriteCompleted.Task.WaitAsync(ct);
                                    int toWrite = Math.Min(buffer.Length, FirstResponse.Length - firstResponseOffset);
                                    Assert.Equal(toWrite, Encoding.ASCII.GetBytes(FirstResponse.AsSpan(firstResponseOffset, toWrite), buffer.Span));
                                    firstResponseOffset += toWrite;
                                    return toWrite;
                                }

                                throw new Exception(nameof(ReadAheadTaskOnConnectionReuse_ExceptionsAreObserved));
                            },
                            WriteAsyncMemoryFunc = (_, _) =>
                            {
                                firstWriteCompleted.TrySetResult();
                                return default;
                            }
                        });
                    }
                });

                // The first request succeeds.
                Assert.Equal("foo", await client.GetStringAsync("http://foo"));

                // The connection throws an exception after the first request.
                // No matter what happens with the second request, we should always be observing the connection exception.
                await Assert.ThrowsAsync<Exception>(() => client.GetAsync("http://foo"));

                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            finally
            {
                TaskScheduler.UnobservedTaskException -= eventHandler;
            }

            Assert.False(seenUnobservedExceptions);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public async Task ExecutionContext_Suppressed_Success()
        {
            await LoopbackServerFactory.CreateClientAndServerAsync(
                uri => Task.Run(() =>
                {
                    using (ExecutionContext.SuppressFlow())
                    using (HttpClient client = CreateHttpClient())
                    {
                        client.GetStringAsync(uri).GetAwaiter().GetResult();
                    }
                }),
                async server =>
                {
                    await server.AcceptConnectionSendResponseAndCloseAsync();
                });
        }

        [OuterLoop("Relies on finalization")]
        [Fact]
        public async Task ExecutionContext_HttpConnectionLifetimeDoesntKeepContextAlive()
        {
            var clientCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await LoopbackServerFactory.CreateClientAndServerAsync(async uri =>
            {
                try
                {
                    using (HttpClient client = CreateHttpClient())
                    {
                        (Task completedWhenFinalized, Task getRequest) = MakeHttpRequestWithTcsSetOnFinalizationInAsyncLocal(client, uri);
                        await getRequest;

                        for (int i = 0; i < 3; i++)
                        {
                            GC.Collect();
                            GC.WaitForPendingFinalizers();
                        }

                        await completedWhenFinalized.WaitAsync(TestHelper.PassingTestTimeout);
                    }
                }
                finally
                {
                    clientCompleted.SetResult();
                }
            }, async server =>
            {
                await server.AcceptConnectionAsync(async connection =>
                {
                    await connection.ReadRequestDataAsync();
                    await connection.SendResponseAsync();

                    await clientCompleted.Task;
                });
            });
        }

        [MethodImpl(MethodImplOptions.NoInlining)] // avoid JIT extending lifetime of the finalizable object
        private static (Task completedOnFinalized, Task getRequest) MakeHttpRequestWithTcsSetOnFinalizationInAsyncLocal(HttpClient client, Uri uri)
        {
            // Put something in ExecutionContext, start the HTTP request, then undo the EC change.
            var al = new AsyncLocal<SetOnFinalized>() { Value = new SetOnFinalized() };
            TaskCompletionSource tcs = al.Value.CompletedWhenFinalized;
            Task t = client.GetStringAsync(uri);
            al.Value = null;

            // Return a task that will complete when the SetOnFinalized is finalized,
            // as well as a task to wait on for the get request; for the get request,
            // we return a continuation to avoid any test-altering issues related to
            // the state machine holding onto stuff.
            t = t.ContinueWith(p => p.GetAwaiter().GetResult());
            return (tcs.Task, t);
        }

        protected sealed class SetOnFinalized
        {
            public readonly TaskCompletionSource CompletedWhenFinalized = new(TaskCreationOptions.RunContinuationsAsynchronously);

            ~SetOnFinalized() => CompletedWhenFinalized.SetResult();
        }
    }

    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.IsNotBrowser))]
    public sealed class SocketsHttpHandler_HttpProtocolTests : HttpProtocolTests
    {
        public SocketsHttpHandler_HttpProtocolTests(ITestOutputHelper output) : base(output) { }

        [Fact]
        public async Task DefaultRequestHeaders_SentUnparsed()
        {
            await LoopbackServer.CreateClientAndServerAsync(async uri =>
            {
                using (HttpClient client = CreateHttpClient())
                {
                    client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.5"); // validation would add spaces
                    client.DefaultRequestHeaders.TryAddWithoutValidation("From", "invalidemail"); // would fail to parse if validated

                    var m = new HttpRequestMessage(HttpMethod.Get, uri) { Version = UseVersion };
                    (await client.SendAsync(TestAsync, m)).Dispose();
                }
            }, async server =>
            {
                List<string> headers = await server.AcceptConnectionSendResponseAndCloseAsync();
                Assert.Contains(headers, header => header.Contains("Accept-Language: en-US,en;q=0.5"));
                Assert.Contains(headers, header => header.Contains("From: invalidemail"));
            });
        }
    }

    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.IsNotBrowser))]
    public sealed class SocketsHttpHandler_HttpProtocolTests_Dribble : HttpProtocolTests_Dribble
    {
        public SocketsHttpHandler_HttpProtocolTests_Dribble(ITestOutputHelper output) : base(output) { }
    }

    public sealed class SocketsHttpHandler_DiagnosticsTest_Http11 : DiagnosticsTest
    {
        public SocketsHttpHandler_DiagnosticsTest_Http11(ITestOutputHelper output) : base(output) { }
    }

    public sealed class SocketsHttpHandler_DiagnosticsTest_Http2 : DiagnosticsTest
    {
        public SocketsHttpHandler_DiagnosticsTest_Http2(ITestOutputHelper output) : base(output) { }
        protected override Version UseVersion => HttpVersion.Version20;
    }

    [ConditionalClass(typeof(HttpClientHandlerTestBase), nameof(IsHttp3Supported))]
    public sealed class SocketsHttpHandler_DiagnosticsTest_Http3 : DiagnosticsTest
    {
        public SocketsHttpHandler_DiagnosticsTest_Http3(ITestOutputHelper output) : base(output) { }
        protected override Version UseVersion => HttpVersion.Version30;
    }

    public sealed class SocketsHttpHandler_HttpClient_SelectedSites_Test : HttpClient_SelectedSites_Test
    {
        public SocketsHttpHandler_HttpClient_SelectedSites_Test(ITestOutputHelper output) : base(output) { }
    }

#if !TARGETS_BROWSER
    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.IsTlsSupported))]
    public sealed class SocketsHttpHandler_HttpClientEKUTest : HttpClientEKUTest
    {
        public SocketsHttpHandler_HttpClientEKUTest(ITestOutputHelper output) : base(output) { }
    }
#endif

    [SkipOnPlatform(TestPlatforms.Browser, "AutomaticDecompression not supported on Browser")]
    public sealed class SocketsHttpHandler_HttpClientHandler_Decompression_Tests : HttpClientHandler_Decompression_Test
    {
        public SocketsHttpHandler_HttpClientHandler_Decompression_Tests(ITestOutputHelper output) : base(output) { }
    }

    [SkipOnPlatform(TestPlatforms.Browser, "Certificates are not supported on Browser")]
    [SkipOnPlatform(TestPlatforms.Wasi, "Certificates are not supported on Wasi")]
    public sealed class SocketsHttpHandler_HttpClientHandler_DangerousAcceptAllCertificatesValidator_Test : HttpClientHandler_DangerousAcceptAllCertificatesValidator_Test
    {
        public SocketsHttpHandler_HttpClientHandler_DangerousAcceptAllCertificatesValidator_Test(ITestOutputHelper output) : base(output) { }
    }

    [SkipOnPlatform(TestPlatforms.Browser, "Certificates are not supported on Browser")]
    [SkipOnPlatform(TestPlatforms.Wasi, "Certificates are not supported on Wasi")]
    public sealed class SocketsHttpHandler_HttpClientHandler_ClientCertificates_Test : HttpClientHandler_ClientCertificates_Test
    {
        public SocketsHttpHandler_HttpClientHandler_ClientCertificates_Test(ITestOutputHelper output) : base(output) { }
    }

    [SkipOnPlatform(TestPlatforms.Browser, "Proxy is not supported on Browser")]
    [SkipOnPlatform(TestPlatforms.Wasi, "Proxy is not supported on Wasi")]
    public sealed class SocketsHttpHandler_HttpClientHandler_DefaultProxyCredentials_Test : HttpClientHandler_DefaultProxyCredentials_Test
    {
        public SocketsHttpHandler_HttpClientHandler_DefaultProxyCredentials_Test(ITestOutputHelper output) : base(output) { }
    }

    public sealed class SocketsHttpHandler_HttpClientHandler_Finalization_Http11_Test : HttpClientHandler_Finalization_Test
    {
        public SocketsHttpHandler_HttpClientHandler_Finalization_Http11_Test(ITestOutputHelper output) : base(output) { }
    }

    public sealed class SocketsHttpHandler_HttpClientHandler_Finalization_Http2_Test : HttpClientHandler_Finalization_Test
    {
        public SocketsHttpHandler_HttpClientHandler_Finalization_Http2_Test(ITestOutputHelper output) : base(output) { }
        protected override Version UseVersion => HttpVersion.Version20;
    }

    [SkipOnPlatform(TestPlatforms.Browser, "MaxConnectionsPerServer not supported on Browser")]
    [SkipOnPlatform(TestPlatforms.Wasi, "MaxConnectionsPerServer not supported on Wasi")]
    public sealed class SocketsHttpHandler_HttpClientHandler_MaxConnectionsPerServer_Test : HttpClientHandler_MaxConnectionsPerServer_Test
    {
        public SocketsHttpHandler_HttpClientHandler_MaxConnectionsPerServer_Test(ITestOutputHelper output) : base(output) { }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [InlineData(true)]
        [InlineData(false)]
        public async Task AppContextSetData_SetDefaultMaxConnectionsPerServer(bool asInt)
        {
            await RemoteExecutor.Invoke(static (asInt) =>
            {
                const int testValue = 123;
                object data = asInt == Boolean.TrueString ? testValue : testValue.ToString();
                AppContext.SetData("System.Net.SocketsHttpHandler.MaxConnectionsPerServer", data);
                var handler = new HttpClientHandler();
                Assert.Equal(testValue, handler.MaxConnectionsPerServer);
            }, asInt.ToString()).DisposeAsync();
        }

        [OuterLoop("Incurs a small delay")]
        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        public async Task SmallConnectionLifetimeWithMaxConnections_PendingRequestUsesDifferentConnection(int lifetimeMilliseconds)
        {
            using (var handler = new SocketsHttpHandler())
            {
                handler.PooledConnectionLifetime = TimeSpan.FromMilliseconds(lifetimeMilliseconds);
                handler.MaxConnectionsPerServer = 1;

                using (HttpClient client = CreateHttpClient(handler))
                {
                    await LoopbackServer.CreateServerAsync(async (server, uri) =>
                    {
                        Task<string> request1 = client.GetStringAsync(uri);
                        Task<string> request2 = client.GetStringAsync(uri);

                        await server.AcceptConnectionAsync(async connection =>
                        {
                            Task secondResponse = server.AcceptConnectionAsync(connection2 =>
                                connection2.ReadRequestHeaderAndSendCustomResponseAsync(LoopbackServer.GetConnectionCloseResponse()));

                            // Wait a small amount of time before sending the first response, so the connection lifetime will expire.
                            Debug.Assert(lifetimeMilliseconds < 100);
                            await Task.Delay(1000);

                            // Second request should not have completed yet, as we haven't completed the first yet.
                            Assert.False(request2.IsCompleted);
                            Assert.False(secondResponse.IsCompleted);

                            // Send the first response and wait for the first request to complete.
                            await connection.ReadRequestHeaderAndSendResponseAsync();
                            await request1;

                            // Now the second request should complete.
                            await secondResponse.WaitAsync(TestHelper.PassingTestTimeout);
                        });
                    });
                }
            }
        }
    }

    [SkipOnPlatform(TestPlatforms.Browser, "Certificates are not supported on Browser")]
    [SkipOnPlatform(TestPlatforms.Wasi, "Certificates are not supported on Wasi")]
    public sealed class SocketsHttpHandler_HttpClientHandler_ServerCertificates_Test : HttpClientHandler_ServerCertificates_Test
    {
        public SocketsHttpHandler_HttpClientHandler_ServerCertificates_Test(ITestOutputHelper output) : base(output) { }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        [PlatformSpecific(TestPlatforms.Windows | TestPlatforms.Linux | TestPlatforms.OSX)]
        public void CreateHttpClientHandler_AllowTlsResume_ConfiguresSslOptions(bool allowTlsResume)
        {
            using HttpClientHandler defaultHandler = CreateHttpClientHandler();
            Assert.True(GetUnderlyingSocketsHttpHandler(defaultHandler).SslOptions.AllowTlsResume);

            using HttpClientHandler instanceHandler = CreateHttpClientHandler(allowTlsResume: allowTlsResume);
            Assert.Equal(allowTlsResume, GetUnderlyingSocketsHttpHandler(instanceHandler).SslOptions.AllowTlsResume);
            Assert.Null(instanceHandler.ServerCertificateCustomValidationCallback);

            using HttpClientHandler versionHandler = CreateHttpClientHandler(UseVersion, allowAllCertificates: false, allowTlsResume: allowTlsResume);
            Assert.Equal(allowTlsResume, GetUnderlyingSocketsHttpHandler(versionHandler).SslOptions.AllowTlsResume);
            Assert.Null(versionHandler.ServerCertificateCustomValidationCallback);

            using HttpClientHandler stringHandler = CreateHttpClientHandler(UseVersion.ToString(), allowTlsResume: allowTlsResume);
            Assert.Equal(allowTlsResume, GetUnderlyingSocketsHttpHandler(stringHandler).SslOptions.AllowTlsResume);
            Assert.NotNull(stringHandler.ServerCertificateCustomValidationCallback);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        [PlatformSpecific(TestPlatforms.Windows | TestPlatforms.Linux | TestPlatforms.OSX)]
        public async Task NoCallback_RevokedCertificate_RevocationChecking_MatchesExpected(bool checkRevocation)
        {
            using Configuration.Certificates.PkiHolder pkiHolder = Configuration.Certificates.GenerateCertificates(
                "localhost", forceRsaCertificate: true);
            pkiHolder.Intermediates[^1].Revoke(pkiHolder.EndEntity, pkiHolder.EndEntity.NotBefore);

            using HttpClientHandler handler = CreateHttpClientHandler(allowTlsResume: false);
            handler.CheckCertificateRevocationList = checkRevocation;
            SocketsHttpHandler socketsHandler = GetUnderlyingSocketsHttpHandler(handler);

            var policy = new X509ChainPolicy
            {
                TrustMode = X509ChainTrustMode.CustomRootTrust,
                RevocationMode = socketsHandler.SslOptions.CertificateRevocationCheckMode,
                RevocationFlag = X509RevocationFlag.EndCertificateOnly,
                DisableCertificateDownloads = true,
                CustomTrustStore = { pkiHolder.IssuerChain[^1] },
            };
            policy.ExtraStore.AddRange(pkiHolder.IssuerChain);
            socketsHandler.SslOptions.CertificateChainPolicy = policy;

            using HttpClient client = CreateHttpClient(handler);
            await LoopbackServerFactory.CreateClientAndServerAsync(async uri =>
            {
                if (checkRevocation)
                {
                    HttpRequestException exception = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(uri));
                    Assert.Equal(HttpRequestError.SecureConnectionError, exception.HttpRequestError);
                    Assert.IsType<AuthenticationException>(exception.InnerException);
                }
                else
                {
                    using HttpResponseMessage response = await client.GetAsync(uri);
                    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                }
            }, async server =>
            {
                try
                {
                    if (checkRevocation)
                    {
                        await server.AcceptConnectionAsync(_ => Task.CompletedTask);
                    }
                    else
                    {
                        await server.HandleRequestAsync();
                    }
                }
                catch (Exception e) when (checkRevocation && (e is AuthenticationException or IOException))
                {
                    _output.WriteLine($"Expected certificate validation failure: {e}");
                }
            },
            options: new GenericLoopbackOptions
            {
                UseSsl = true,
                Certificate = pkiHolder.EndEntity,
                SslProtocols = SslProtocols.None,
            });

            using X509Chain chain = new X509Chain();
            chain.ChainPolicy = policy;
            Assert.Equal(!checkRevocation, chain.Build(pkiHolder.EndEntity));
            Assert.Equal(checkRevocation ? X509ChainStatusFlags.Revoked : X509ChainStatusFlags.NoError,
                chain.ChainStatus.Aggregate(X509ChainStatusFlags.NoError, (flags, status) => flags | status.Status));
        }
    }

    [SkipOnPlatform(TestPlatforms.Browser, "ResponseDrainTimeout is not supported on Browser")]
    public sealed class SocketsHttpHandler_HttpClientHandler_ResponseDrain_Test : HttpClientHandler_ResponseDrain_Test
    {
        protected override void SetResponseDrainTimeout(HttpClientHandler handler, TimeSpan time)
        {
            SocketsHttpHandler s = (SocketsHttpHandler)GetUnderlyingSocketsHttpHandler(handler);
            Assert.NotNull(s);
            s.ResponseDrainTimeout = time;
        }

        public SocketsHttpHandler_HttpClientHandler_ResponseDrain_Test(ITestOutputHelper output) : base(output) { }

        [Fact]
        public void MaxResponseDrainSize_Roundtrips()
        {
            using (var handler = new SocketsHttpHandler())
            {
                Assert.Equal(1024 * 1024, handler.MaxResponseDrainSize);

                handler.MaxResponseDrainSize = 0;
                Assert.Equal(0, handler.MaxResponseDrainSize);

                handler.MaxResponseDrainSize = int.MaxValue;
                Assert.Equal(int.MaxValue, handler.MaxResponseDrainSize);
            }
        }

        [Fact]
        public void MaxResponseDrainSize_InvalidArgument_Throws()
        {
            using (var handler = new SocketsHttpHandler())
            {
                Assert.Equal(1024 * 1024, handler.MaxResponseDrainSize);

                AssertExtensions.Throws<ArgumentOutOfRangeException>("value", () => handler.MaxResponseDrainSize = -1);
                AssertExtensions.Throws<ArgumentOutOfRangeException>("value", () => handler.MaxResponseDrainSize = int.MinValue);

                Assert.Equal(1024 * 1024, handler.MaxResponseDrainSize);
            }
        }

        [Fact]
        public async Task MaxResponseDrainSize_SetAfterUse_Throws()
        {
            using (var handler = new SocketsHttpHandler())
            using (HttpClient client = CreateHttpClient(handler))
            {
                handler.MaxResponseDrainSize = 1;
                await Assert.ThrowsAnyAsync<Exception>(() => client.GetAsync(InvalidUri));
                Assert.Equal(1, handler.MaxResponseDrainSize);
                Assert.Throws<InvalidOperationException>(() => handler.MaxResponseDrainSize = 1);
            }
        }

        [Fact]
        public void ResponseDrainTimeout_Roundtrips()
        {
            using (var handler = new SocketsHttpHandler())
            {
                Assert.Equal(TimeSpan.FromSeconds(2), handler.ResponseDrainTimeout);

                handler.ResponseDrainTimeout = TimeSpan.Zero;
                Assert.Equal(TimeSpan.Zero, handler.ResponseDrainTimeout);

                handler.ResponseDrainTimeout = TimeSpan.FromTicks(int.MaxValue);
                Assert.Equal(TimeSpan.FromTicks(int.MaxValue), handler.ResponseDrainTimeout);
            }
        }

        [Fact]
        public void MaxResponseDraiTime_InvalidArgument_Throws()
        {
            using (var handler = new SocketsHttpHandler())
            {
                Assert.Equal(TimeSpan.FromSeconds(2), handler.ResponseDrainTimeout);

                AssertExtensions.Throws<ArgumentOutOfRangeException>("value", () => handler.ResponseDrainTimeout = TimeSpan.FromSeconds(-1));
                AssertExtensions.Throws<ArgumentOutOfRangeException>("value", () => handler.ResponseDrainTimeout = TimeSpan.MaxValue);
                AssertExtensions.Throws<ArgumentOutOfRangeException>("value", () => handler.ResponseDrainTimeout = TimeSpan.FromSeconds(int.MaxValue));

                Assert.Equal(TimeSpan.FromSeconds(2), handler.ResponseDrainTimeout);
            }
        }

        [Fact]
        public async Task ResponseDrainTimeout_SetAfterUse_Throws()
        {
            using (var handler = new SocketsHttpHandler())
            using (HttpClient client = CreateHttpClient(handler))
            {
                handler.ResponseDrainTimeout = TimeSpan.FromSeconds(42);
                await Assert.ThrowsAnyAsync<Exception>(() => client.GetAsync(InvalidUri));
                Assert.Equal(TimeSpan.FromSeconds(42), handler.ResponseDrainTimeout);
                Assert.Throws<InvalidOperationException>(() => handler.ResponseDrainTimeout = TimeSpan.FromSeconds(42));
            }
        }

        [OuterLoop]
        [Theory]
        [InlineData(1024 * 1024 * 2, 9_500, 1024 * 1024 * 3, LoopbackServer.ContentMode.ContentLength)]
        [InlineData(1024 * 1024 * 2, 9_500, 1024 * 1024 * 3, LoopbackServer.ContentMode.SingleChunk)]
        [InlineData(1024 * 1024 * 2, 9_500, 1024 * 1024 * 13, LoopbackServer.ContentMode.BytePerChunk)]
        public async Task GetAsyncWithMaxConnections_DisposeBeforeReadingToEnd_DrainsRequestsUnderMaxDrainSizeAndReusesConnection(int totalSize, int readSize, int maxDrainSize, LoopbackServer.ContentMode mode)
        {
            await LoopbackServer.CreateClientAndServerAsync(
                async url =>
                {
                    var handler = new SocketsHttpHandler();
                    handler.MaxResponseDrainSize = maxDrainSize;
                    handler.ResponseDrainTimeout = Timeout.InfiniteTimeSpan;

                    // Set MaxConnectionsPerServer to 1.  This will ensure we will wait for the previous request to drain (or fail to)
                    handler.MaxConnectionsPerServer = 1;

                    using (HttpClient client = CreateHttpClient(handler))
                    {
                        HttpResponseMessage response1 = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
                        ValidateResponseHeaders(response1, totalSize, mode);

                        // Read part but not all of response
                        Stream responseStream = await response1.Content.ReadAsStreamAsync(TestAsync);
                        await ReadToByteCount(responseStream, readSize);

                        response1.Dispose();

                        // Issue another request.  We'll confirm that it comes on the same connection.
                        HttpResponseMessage response2 = await client.GetAsync(url);
                        ValidateResponseHeaders(response2, totalSize, mode);
                        Assert.Equal(totalSize, (await response2.Content.ReadAsStringAsync()).Length);
                    }
                },
                async server =>
                {
                    string content = new string('a', totalSize);
                    string response = LoopbackServer.GetContentModeResponse(mode, content);
                    await server.AcceptConnectionAsync(async connection =>
                    {
                        await server.ListenSocket.CloseAsync(); // Shut down the listen socket so attempts at additional connections would fail on the client
                        await connection.ReadRequestHeaderAndSendCustomResponseAsync(response);
                        await connection.ReadRequestHeaderAndSendCustomResponseAsync(response);
                    });
                });
        }

        [OuterLoop]
        [Theory]
        [InlineData(100_000, 0, LoopbackServer.ContentMode.ContentLength)]
        [InlineData(100_000, 0, LoopbackServer.ContentMode.SingleChunk)]
        [InlineData(100_000, 0, LoopbackServer.ContentMode.BytePerChunk)]
        public async Task GetAsyncWithMaxConnections_DisposeLargerThanMaxDrainSize_KillsConnection(int totalSize, int maxDrainSize, LoopbackServer.ContentMode mode)
        {
            await LoopbackServer.CreateClientAndServerAsync(
                async url =>
                {
                    var handler = new SocketsHttpHandler();
                    handler.MaxResponseDrainSize = maxDrainSize;
                    handler.ResponseDrainTimeout = Timeout.InfiniteTimeSpan;

                    // Set MaxConnectionsPerServer to 1.  This will ensure we will wait for the previous request to drain (or fail to)
                    handler.MaxConnectionsPerServer = 1;

                    using (HttpClient client = CreateHttpClient(handler))
                    {
                        HttpResponseMessage response1 = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
                        ValidateResponseHeaders(response1, totalSize, mode);
                        response1.Dispose();

                        // Issue another request.  We'll confirm that it comes on a new connection.
                        HttpResponseMessage response2 = await client.GetAsync(url);
                        ValidateResponseHeaders(response2, totalSize, mode);
                        Assert.Equal(totalSize, (await response2.Content.ReadAsStringAsync()).Length);
                    }
                },
                async server =>
                {
                    string content = new string('a', totalSize);
                    await server.AcceptConnectionAsync(async connection =>
                    {
                        await connection.ReadRequestHeaderAsync();
                        try
                        {
                            await connection.WriteStringAsync(LoopbackServer.GetContentModeResponse(mode, content, connectionClose: false));
                        }
                        catch (Exception) { }     // Eat errors from client disconnect.

                        await server.AcceptConnectionSendCustomResponseAndCloseAsync(LoopbackServer.GetContentModeResponse(mode, content, connectionClose: true));
                    });
                });
        }

        [OuterLoop]
        [Theory]
        [InlineData(LoopbackServer.ContentMode.ContentLength)]
        [InlineData(LoopbackServer.ContentMode.SingleChunk)]
        [InlineData(LoopbackServer.ContentMode.BytePerChunk)]
        public async Task GetAsyncWithMaxConnections_DrainTakesLongerThanTimeout_KillsConnection(LoopbackServer.ContentMode mode)
        {
            const int ContentLength = 10_000;

            await LoopbackServer.CreateClientAndServerAsync(
                async url =>
                {
                    var handler = new SocketsHttpHandler();
                    handler.MaxResponseDrainSize = int.MaxValue;
                    handler.ResponseDrainTimeout = TimeSpan.FromMilliseconds(1);

                    // Set MaxConnectionsPerServer to 1.  This will ensure we will wait for the previous request to drain (or fail to)
                    handler.MaxConnectionsPerServer = 1;

                    using (HttpClient client = CreateHttpClient(handler))
                    {
                        client.Timeout = Timeout.InfiniteTimeSpan;

                        HttpResponseMessage response1 = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
                        ValidateResponseHeaders(response1, ContentLength, mode);
                        response1.Dispose();

                        // Issue another request.  We'll confirm that it comes on a new connection.
                        HttpResponseMessage response2 = await client.GetAsync(url);
                        ValidateResponseHeaders(response2, ContentLength, mode);
                        Assert.Equal(ContentLength, (await response2.Content.ReadAsStringAsync()).Length);
                    }
                },
                async server =>
                {
                    string content = new string('a', ContentLength);
                    await server.AcceptConnectionAsync(async connection =>
                    {
                        string response = LoopbackServer.GetContentModeResponse(mode, content, connectionClose: false);
                        await connection.ReadRequestHeaderAsync();
                        try
                        {
                            // Write out only part of the response
                            await connection.WriteStringAsync(response.Substring(0, response.Length / 2));
                        }
                        catch (Exception) { }     // Eat errors from client disconnect.

                        response = LoopbackServer.GetContentModeResponse(mode, content, connectionClose: true);
                        await server.AcceptConnectionSendCustomResponseAndCloseAsync(response);
                    });
                });
        }
    }

    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.IsNotBrowser))]
    public sealed class SocketsHttpHandler_PostScenarioTest : PostScenarioTest
    {
        public SocketsHttpHandler_PostScenarioTest(ITestOutputHelper output) : base(output) { }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/129223", TestPlatforms.Wasi)]
        public async Task DisposeTargetStream_ThrowsObjectDisposedException(bool knownLength)
        {
            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await LoopbackServerFactory.CreateClientAndServerAsync(async uri =>
            {
                try
                {
                    using (HttpClient client = CreateHttpClient())
                    {
                        Task t = client.PostAsync(uri, new DisposeStreamWhileCopyingContent(knownLength));
                        Assert.IsType<ObjectDisposedException>((await Assert.ThrowsAsync<HttpRequestException>(() => t)).InnerException);
                    }
                }
                finally
                {
                    tcs.SetResult();
                }
            }, server => tcs.Task);
        }

        private sealed class DisposeStreamWhileCopyingContent : HttpContent
        {
            private readonly bool _knownLength;

            public DisposeStreamWhileCopyingContent(bool knownLength) => _knownLength = knownLength;

            protected override async Task SerializeToStreamAsync(Stream stream, TransportContext context)
            {
                await stream.WriteAsync(new byte[42], 0, 42);
                stream.Dispose();
            }

            protected override bool TryComputeLength(out long length)
            {
                if (_knownLength)
                {
                    length = 42;
                    return true;
                }
                else
                {
                    length = 0;
                    return false;
                }
            }
        }
    }

    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.IsBrowserDomSupportedOrNotBrowser))]
    public sealed class SocketsHttpHandler_ResponseStreamTest : ResponseStreamTest
    {
        public SocketsHttpHandler_ResponseStreamTest(ITestOutputHelper output) : base(output) { }
    }

    [ActiveIssue("https://github.com/dotnet/runtime/issues/37669", TestPlatforms.Browser)]
    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.IsTlsSupported))]
    public sealed class SocketsHttpHandler_HttpClientHandler_SslProtocols_Test : HttpClientHandler_SslProtocols_Test
    {
        public SocketsHttpHandler_HttpClientHandler_SslProtocols_Test(ITestOutputHelper output) : base(output) { }
    }

    [SkipOnPlatform(TestPlatforms.Browser, "UseProxy not supported on Browser")]
    public sealed class SocketsHttpHandler_HttpClientHandler_Proxy_Test : HttpClientHandler_Proxy_Test
    {
        public SocketsHttpHandler_HttpClientHandler_Proxy_Test(ITestOutputHelper output) : base(output) { }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsTlsSupported))]
        [InlineData(true)]
        [InlineData(false)]
        public async Task Proxy_Https_Succeeds(bool secureUri)
        {
            var releaseServer = new TaskCompletionSource();
            await LoopbackServer.CreateClientAndServerAsync(async uri =>
            {
                bool validationCalled = false;
                using SocketsHttpHandler handler = CreateSocketsHttpHandler(allowAllCertificates: true);

                handler.Proxy = new UseSpecifiedUriWebProxy(uri, new NetworkCredential("abc", "password"));
                handler.SslOptions.AllowTlsResume = false;
                handler.SslOptions.RemoteCertificateValidationCallback = (sender, certificate, chain, error) =>
                {
                    validationCalled = true;
                    return true;
                };

                using (HttpClient client = CreateHttpClient(handler))
                {
                    HttpResponseMessage response = await client.GetAsync(secureUri ? "https://foo.bar/" : "http://foo.bar/");
                    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                    Assert.True(validationCalled);

                }
            }, server => server.AcceptConnectionAsync(async connection =>
            {
                await connection.ReadRequestHeaderAndSendResponseAsync();
                if (secureUri)
                {
                    // client will send CONNECT and if that succeeds it will negotiate TLS

                    var sslConnection = await LoopbackServer.Connection.CreateAsync(null, connection.Stream, new LoopbackServer.Options { UseSsl = true });
                    await sslConnection.ReadRequestHeaderAndSendResponseAsync();
                }
            }),
            new LoopbackServer.Options { UseSsl = true });
        }

        [ConditionalTheory(typeof(SocketsHttpHandler), nameof(SocketsHttpHandler.IsSupported))]
        [InlineData("1.1", HttpVersionPolicy.RequestVersionExact, false)]
        [InlineData("1.1", HttpVersionPolicy.RequestVersionOrHigher, false)]
        [InlineData("2.0", HttpVersionPolicy.RequestVersionExact, false)]
        [InlineData("2.0", HttpVersionPolicy.RequestVersionOrHigher, false)]
        [InlineData("2.0", HttpVersionPolicy.RequestVersionOrLower, false)]
        [InlineData("1.1", HttpVersionPolicy.RequestVersionExact, true)]
        [InlineData("2.0", HttpVersionPolicy.RequestVersionExact, true)]
        [InlineData("2.0", HttpVersionPolicy.RequestVersionOrLower, true)]
        public async Task ProxiedRequest_UsesConnectTunnelForHttpsAndCleartextHttp2(string version, HttpVersionPolicy versionPolicy, bool useSsl)
        {
            if (useSsl && !PlatformDetection.IsTlsSupported)
            {
                // TLS is not supported on this platform
                return;
            }

            Version requestVersion = Version.Parse(version);

            if (useSsl && requestVersion.Major == 2 && !PlatformDetection.SupportsAlpn)
            {
                // Negotiating HTTP/2 over TLS requires ALPN.
                return;
            }

            // HTTPS requests always tunnel through the proxy using CONNECT. Cleartext (http://) requests are
            // only tunneled when they require HTTP/2 (h2c, which can't use the proxy's absolute-form request line);
            // otherwise they are forwarded using an absolute-form HTTP/1.1 request line.
            bool useHttp2 = requestVersion.Major == 2 && (versionPolicy != HttpVersionPolicy.RequestVersionOrLower || useSsl);
            bool expectConnectTunnel = useSsl || useHttp2;
            Version expectedResponseVersion = useHttp2 ? HttpVersion.Version20 : HttpVersion.Version11;

            using LoopbackProxyServer proxy = LoopbackProxyServer.Create();

            await GetFactoryForVersion(expectedResponseVersion).CreateClientAndServerAsync(
                async uri =>
                {
                    using SocketsHttpHandler handler = CreateSocketsHttpHandler(allowAllCertificates: true);
                    handler.Proxy = new UseSpecifiedUriWebProxy(proxy.Uri);
                    using HttpClient client = CreateHttpClient(handler);

                    HttpRequestMessage request = new(HttpMethod.Get, uri)
                    {
                        Version = requestVersion,
                        VersionPolicy = versionPolicy
                    };

                    using HttpResponseMessage response = await client.SendAsync(TestAsync, request);
                    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                    Assert.Equal(expectedResponseVersion, response.Version);
                    Assert.Equal("Echo", await response.Content.ReadAsStringAsync());
                },
                async server => await server.HandleRequestAsync(content: "Echo"),
                options: new GenericLoopbackOptions { UseSsl = useSsl });

            Assert.NotEmpty(proxy.Requests);

            // A tunneled request must have used a CONNECT request; a forwarded request must have used an
            // absolute-form HTTP/1.1 request line.
            Assert.All(proxy.Requests, r => Assert.StartsWith(expectConnectTunnel ? "CONNECT " : "GET http://", r.RequestLine));
        }
    }

    public abstract class SocketsHttpHandler_TrailingHeaders_Test : HttpClientHandlerTestBase
    {
        public SocketsHttpHandler_TrailingHeaders_Test(ITestOutputHelper output) : base(output) { }

        protected static byte[] DataBytes = "data"u8.ToArray();

        protected static readonly IList<HttpHeaderData> TrailingHeaders = new HttpHeaderData[] {
            new HttpHeaderData("MyCoolTrailerHeader", "amazingtrailer"),
            new HttpHeaderData("EmptyHeader", ""),
            new HttpHeaderData("Accept-Encoding", "identity,gzip"),
            new HttpHeaderData("Hello", "World") };

        protected static Frame MakeDataFrame(int streamId, byte[] data, bool endStream = false) =>
            new DataFrame(data, (endStream ? FrameFlags.EndStream : FrameFlags.None), 0, streamId);

        [Fact]
        public async Task GetAsync_NoTrailers_EmptyCollection()
        {
            await LoopbackServerFactory.CreateClientAndServerAsync(async uri =>
            {
                HttpClient client = CreateHttpClient();
                using HttpResponseMessage response = await client.GetAsync(uri);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.NotNull(response.TrailingHeaders);
                Assert.Empty(response.TrailingHeaders);
            }, server => server.AcceptConnectionSendResponseAndCloseAsync(content: "data"));
        }

        protected abstract Task AcceptConnectionAndSendResponseAsync(
            GenericLoopbackServer server,
            byte[] responseData,
            IList<HttpHeaderData> headers,
            IList<HttpHeaderData> trailers,
            SemaphoreSlim writeDataAgain = null);

        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.SupportsAlpn))]
        public async Task GetAsync_TrailingHeadersReceived(bool emptyContent, bool includeContentLength)
        {
            if (UseVersion.Major == 1 && includeContentLength)
            {
                throw new SkipTestException("HTTP/1.1 trailers are only supported with chunked encoding.");
            }

            await LoopbackServerFactory.CreateClientAndServerAsync(async uri =>
            {
                using HttpClient client = CreateHttpClient();
                using HttpResponseMessage response = await client.GetAsync(uri);

                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                byte[] content = await response.Content.ReadAsByteArrayAsync();
                if (emptyContent)
                {
                    Assert.Empty(content);
                }
                else
                {
                    Assert.Equal(DataBytes, content);
                }

                Assert.Equal(TrailingHeaders.Count, response.TrailingHeaders.Count());
                Assert.Contains("amazingtrailer", response.TrailingHeaders.GetValues("MyCoolTrailerHeader"));
                Assert.Contains("World", response.TrailingHeaders.GetValues("Hello"));
            }, async server =>
            {
                byte[] data = emptyContent ? [] : DataBytes;
                HttpHeaderData[] headers = includeContentLength ? [new HttpHeaderData("Content-Length", DataBytes.Length.ToString())] : [];
                await AcceptConnectionAndSendResponseAsync(server, data, headers, TrailingHeaders);
            });
        }

        [InlineData(false)]
        [InlineData(true)]
        [ConditionalTheory]
        public async Task GetAsync_UseResponseHeadersReadOption_TrailingHeadersReceived(bool includeContentLength)
        {
            if (UseVersion.Major == 1 && includeContentLength)
            {
                throw new SkipTestException("HTTP/1.1 trailers are only supported with chunked encoding.");
            }

            SemaphoreSlim sendDataAgain = new SemaphoreSlim(0);

            await LoopbackServerFactory.CreateClientAndServerAsync(async uri =>
            {
                using HttpClient client = CreateHttpClient();
                using HttpResponseMessage response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead);

                Assert.Equal(HttpStatusCode.OK, response.StatusCode);

                // Pending read on the response content.
                Assert.Empty(response.TrailingHeaders);

                Stream stream = await response.Content.ReadAsStreamAsync();
                byte[] data = new byte[100];
                await stream.ReadAsync(data);

                // Haven't reached stream EOF yet, trailers are not received.
                Assert.Empty(response.TrailingHeaders);

                // Trigger sending the more data and the trailers.
                sendDataAgain.Release();

                // Read data until EOF is reached.
                while (await stream.ReadAsync(data) != 0) ;

                Assert.Equal(TrailingHeaders.Count, response.TrailingHeaders.Count());
                Assert.Contains("amazingtrailer", response.TrailingHeaders.GetValues("MyCoolTrailerHeader"));
                Assert.Contains("World", response.TrailingHeaders.GetValues("Hello"));
            }, async server =>
            {
                HttpHeaderData[] headers = includeContentLength ? [new HttpHeaderData("Content-Length", DataBytes.Length.ToString())] : [];
                await AcceptConnectionAndSendResponseAsync(server, DataBytes, headers, TrailingHeaders, sendDataAgain);
            });
        }

        [Theory]
        [InlineData("Age", "1")]
        // [SuppressMessage("Microsoft.Security", "CS002:SecretInNextLine", Justification="Suppression approved. Unit test dummy authorisation header.")]
        [InlineData("Authorization", "test")]
        [InlineData("Cache-Control", "no-cache")]
        [InlineData("Content-Disposition", "inline")]
        [InlineData("Content-Encoding", "gzip")]
        [InlineData("Content-Length", "22")]
        [InlineData("Content-Location", "/content")]
        [InlineData("Content-Range", "bytes 200-1000/67589")]
        [InlineData("Content-type", "foo/bar")]
        [InlineData("Date", "Wed, 21 Oct 2015 07:28:00 GMT")]
        [InlineData("Expect", "100-continue")]
        [InlineData("Expires", "Wed, 21 Oct 2015 07:28:00 GMT")]
        [InlineData("Host", "foo")]
        [InlineData("If-Match", "Wed, 21 Oct 2015 07:28:00 GMT")]
        [InlineData("If-Modified-Since", "Wed, 21 Oct 2015 07:28:00 GMT")]
        [InlineData("If-None-Match", "*")]
        [InlineData("If-Range", "Wed, 21 Oct 2015 07:28:00 GMT")]
        [InlineData("If-Unmodified-Since", "Wed, 21 Oct 2015 07:28:00 GMT")]
        [InlineData("Location", "/index.html")]
        [InlineData("Max-Forwards", "2")]
        [InlineData("Pragma", "no-cache")]
        [InlineData("Proxy-Authenticate", "Basic")]
        [InlineData("Proxy-Authorization", "test")]
        [InlineData("Range", "5/10")]
        [InlineData("Retry-After", "20")]
        [InlineData("Set-Cookie", "foo=bar")]
        [InlineData("Set-Cookie2", "foo=bar")]
        [InlineData("TE", "boo")]
        [InlineData("Trailer", "test")]
        [InlineData("Transfer-Encoding", "chunked")]
        [InlineData("Transfer-Encoding", "gzip")]
        [InlineData("Vary", "*")]
        [InlineData("Warning", "300 - \"Be Warned!\"")]
        [InlineData("WWW-Authenticate", "Basic")]
        public async Task GetAsync_ForbiddenTrailingHeaders_Ignores(string name, string value)
        {
            string trailerName = UseVersion.Major > 1 ? name.ToLowerInvariant() : name;
            HttpHeaderData[] headers =
            [
                new("cache-control", "no-cache"),
                new("content-type", "text/plain")
            ];
            HttpHeaderData[] trailers =
            [
                new("set-cookie", "yummy"),
                new("mycooltrailerheader", "amazingtrailer"),
                new(trailerName, value),
                new("server", "Loopback"),
                new("content-md5", "Q2hlY2sgSW50ZWdyaXR5IQ=="),
                new("accept-encoding", "identity,gzip"),
                new(trailerName, value)
            ];

            await LoopbackServerFactory.CreateClientAndServerAsync(async url =>
            {
                using HttpClient client = CreateHttpClient();
                using HttpResponseMessage response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Equal(UseVersion, response.Version);
                Assert.Equal("data", await response.Content.ReadAsStringAsync());
                Assert.Equal("no-cache", Assert.Single(response.Headers.NonValidated["cache-control"]));
                Assert.Equal("text/plain", Assert.Single(response.Content.Headers.NonValidated["content-type"]));
                Assert.False(response.TrailingHeaders.NonValidated.Contains(name));
                Assert.False(response.TrailingHeaders.NonValidated.Contains("set-cookie"));
                Assert.Equal(4, response.TrailingHeaders.NonValidated.Count);
                Assert.Equal("amazingtrailer", Assert.Single(response.TrailingHeaders.NonValidated["mycooltrailerheader"]));
                Assert.Equal("Loopback", Assert.Single(response.TrailingHeaders.NonValidated["server"]));
                Assert.Equal("Q2hlY2sgSW50ZWdyaXR5IQ==", Assert.Single(response.TrailingHeaders.NonValidated["content-md5"]));
                Assert.Equal("identity,gzip", Assert.Single(response.TrailingHeaders.NonValidated["accept-encoding"]));
            }, async server => await AcceptConnectionAndSendResponseAsync(server, DataBytes, headers, trailers));
        }
    }

    [SkipOnPlatform(TestPlatforms.Browser, "HTTP/1 trailers are not supported by most major browsers")]
    public sealed class SocketsHttpHandler_Http1_TrailingHeaders_Test : SocketsHttpHandler_TrailingHeaders_Test
    {
        public SocketsHttpHandler_Http1_TrailingHeaders_Test(ITestOutputHelper output) : base(output) { }

        protected override async Task AcceptConnectionAndSendResponseAsync(
            GenericLoopbackServer server,
            byte[] responseData,
            IList<HttpHeaderData> headers,
            IList<HttpHeaderData> trailers,
            SemaphoreSlim writeDataAgain = null)
        {
            Debug.Assert(!headers.Any(h => h.Name is "Content-Length"));

            await using LoopbackServer.Connection connection = (LoopbackServer.Connection)await server.EstablishGenericConnectionAsync();
            await connection.ReadRequestHeaderAsync();
            await connection.ReadRequestBodyAsync();

            StringBuilder bld = new StringBuilder();
            bld.Append("HTTP/1.1 200 OK\r\n");
            bld.Append(LoopbackServer.CorsHeaders);
            bld.Append("Connection: close\r\n");

            if (!headers.Any(h => h.Name is "Transfer-Encoding"))
            {
                bld.Append("Transfer-Encoding: chunked\r\n");
            }

            AppendHeaders(headers);
            if (trailers.Any())
            {
                bld.Append($"Trailer: {string.Join(", ", trailers.Select(t => t.Name))}\r\n");
            }

            bld.Append("\r\n");

            // Write the headers to the connection.
            await connection.WriteStringAsync(bld.ToString());

            // Write the data.
            await WriteDataAsync();

            if (writeDataAgain is not null)
            {
                // We were requested to wait and write more data.
                await writeDataAgain.WaitAsync();
                await WriteDataAsync();
            }

            // Reset the StringBuilder and write the trailers.
            bld.Clear();
            bld.Append("0\r\n");
            AppendHeaders(trailers);
            bld.Append("\r\n");
            await connection.WriteStringAsync(bld.ToString());

            async ValueTask WriteDataAsync()
            {
                if (responseData.Length > 0)
                {
                    await connection.WriteStringAsync($"{responseData.Length:X}\r\n");
                    await connection.SendResponseAsync(responseData);
                    await connection.WriteStringAsync("\r\n");
                }
            }

            void AppendHeaders(IList<HttpHeaderData> theHeaders)
            {
                foreach (HttpHeaderData headerData in theHeaders)
                {
                    bld.Append($"{headerData.Name}: {headerData.Value}\r\n");
                }
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task GetAsyncDefaultCompletionOption_TrailingHeaders_Available(bool includeTrailerHeader)
        {
            await LoopbackServer.CreateServerAsync(async (server, url) =>
            {
                using (HttpClientHandler handler = CreateHttpClientHandler())
                using (HttpClient client = CreateHttpClient(handler))
                {
                    Task<HttpResponseMessage> getResponseTask = client.GetAsync(url);
                    await TestHelper.WhenAllCompletedOrAnyFailed(
                        getResponseTask,
                        server.AcceptConnectionSendCustomResponseAndCloseAsync(
                            "HTTP/1.1 200 OK\r\n" +
                            LoopbackServer.CorsHeaders +
                            "Connection: close\r\n" +
                            "Transfer-Encoding: chunked\r\n" +
                            (includeTrailerHeader ? "Trailer: MyCoolTrailerHeader, Hello\r\n" : "") +
                            "\r\n" +
                            "4\r\n" +
                            "data\r\n" +
                            "0\r\n" +
                            "MyCoolTrailerHeader: amazingtrailer\r\n" +
                            "Accept-encoding: identity,gzip\r\n" +
                            "Hello: World\r\n" +
                            "\r\n"));

                    using (HttpResponseMessage response = await getResponseTask)
                    {
                        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                        Assert.Contains("chunked", response.Headers.GetValues("Transfer-Encoding"));

                        // Check the Trailer header.
                        if (includeTrailerHeader)
                        {
                            Assert.Contains("MyCoolTrailerHeader", response.Headers.GetValues("Trailer"));
                            Assert.Contains("Hello", response.Headers.GetValues("Trailer"));
                        }

                        Assert.Contains("amazingtrailer", response.TrailingHeaders.GetValues("MyCoolTrailerHeader"));
                        Assert.Contains("World", response.TrailingHeaders.GetValues("Hello"));
                        Assert.Contains("identity,gzip", response.TrailingHeaders.GetValues("Accept-encoding"));

                        string data = await response.Content.ReadAsStringAsync();
                        Assert.Contains("data", data);
                        // Trailers should not be part of the content data.
                        Assert.DoesNotContain("MyCoolTrailerHeader", data);
                        Assert.DoesNotContain("amazingtrailer", data);
                        Assert.DoesNotContain("Hello", data);
                        Assert.DoesNotContain("World", data);
                    }
                }
            });
        }

        // TODO: Consider generalizing the the test cases below this line to HTTP/2 and HTTP/3.
        [Theory]
        [InlineData(1024, 1023)]
        [InlineData(1024, 1024)]
        [InlineData(1024, 1025)]
        [InlineData(1024 * 1024, 1024 * 1024)]
        [InlineData(1024 * 1024, 1024 * 1024 + 1)]
        public async Task GetAsync_TrailingHeadersLimitExceeded_Throws(int maxResponseHeadersLength, int responseHeadersLength)
        {
            Assert.Equal(0, maxResponseHeadersLength % 1024);

            var sb = new StringBuilder()
                .Append("HTTP/1.1 200 OK\r\n")
                .Append("Connection: close\r\n")
                .Append("Transfer-Encoding: chunked\r\n\r\n");

            // Both regular and trailing response headers count against the same length limit
            int headerBytesRemaining = responseHeadersLength - sb.Length;

            sb.Append("0\r\n"); // chunked content

            const string HeaderLine = "Test: value";

            while (headerBytesRemaining > HeaderLine.Length * 2)
            {
                sb.Append(HeaderLine).Append("\r\n");
                headerBytesRemaining -= (HeaderLine.Length + 2);
            }

            sb.Append("Test: ");
            sb.Append('a', headerBytesRemaining - "Test: \r\n\r\n".Length);
            sb.Append("\r\n");

            sb.Append("\r\n");

            string response = sb.ToString();

            await LoopbackServer.CreateClientAndServerAsync(
                async uri =>
                {
                    using HttpClientHandler handler = CreateHttpClientHandler();
                    using HttpClient client = CreateHttpClient(handler);

                    handler.MaxResponseHeadersLength = maxResponseHeadersLength / 1024;

                    if (responseHeadersLength > maxResponseHeadersLength)
                    {
                        HttpRequestException exception = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(uri));
                        Assert.Contains("exceeded", exception.Message);
                    }
                    else
                    {
                        (await client.GetAsync(uri)).Dispose();
                    }
                },
                async server =>
                {
                    try
                    {
                        await server.AcceptConnectionSendCustomResponseAndCloseAsync(response);
                    }
                    catch { }
                });
        }
    }

    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.SupportsAlpn))]
    public sealed class SocketsHttpHandler_Http2_TrailingHeaders_Test : SocketsHttpHandler_TrailingHeaders_Test
    {
        public SocketsHttpHandler_Http2_TrailingHeaders_Test(ITestOutputHelper output) : base(output) { }
        protected override Version UseVersion => HttpVersion.Version20;

        protected override async Task AcceptConnectionAndSendResponseAsync(
            GenericLoopbackServer server,
            byte[] responseData,
            IList<HttpHeaderData> headers,
            IList<HttpHeaderData> trailers,
            SemaphoreSlim writeDataAgain = null)
        {
            await using Http2LoopbackConnection connection = (Http2LoopbackConnection)await server.EstablishGenericConnectionAsync();
            (int streamId, _) = await connection.ReadAndParseRequestHeaderAsync();
            await connection.SendResponseHeadersAsync(streamId, endStream: false, headers: headers);

            // Response data
            if (responseData.Length > 0)
            {
                await connection.WriteFrameAsync(MakeDataFrame(streamId, DataBytes));
            }

            if (writeDataAgain is not null)
            {
                // We were requested to wait and write more data.
                await writeDataAgain.WaitAsync();
                if (responseData.Length > 0)
                {
                    await connection.WriteFrameAsync(MakeDataFrame(streamId, DataBytes));
                }
            }

            // Additional trailing header frame.
            await connection.SendResponseHeadersAsync(streamId, isTrailingHeader: true, headers: trailers, endStream: true);
        }

        [Fact]
        public async Task GetAsync_IndexedForbiddenTrailingHeaders_Ignores()
        {
            const int StaticAcceptEncodingIndex = 16;
            const int StaticAgeIndex = 21;
            const int StaticSetCookieIndex = 55;

            await LoopbackServerFactory.CreateClientAndServerAsync(async uri =>
            {
                using HttpClient client = CreateHttpClient();
                using HttpResponseMessage response = await client.GetAsync(uri);

                Assert.Equal(UseVersion, response.Version);
                Assert.False(response.TrailingHeaders.NonValidated.Contains("age"));
                Assert.False(response.TrailingHeaders.NonValidated.Contains("set-cookie"));
                Assert.Equal(2, response.TrailingHeaders.NonValidated.Count);
                Assert.Equal("gzip, deflate", Assert.Single(response.TrailingHeaders.NonValidated["accept-encoding"]));
                Assert.Equal("kept", Assert.Single(response.TrailingHeaders.NonValidated["x-trailer"]));
            }, async server =>
            {
                await using Http2LoopbackConnection connection = (Http2LoopbackConnection)await server.EstablishGenericConnectionAsync();
                int streamId = await connection.ReadRequestHeaderAsync();
                await connection.SendDefaultResponseHeadersAsync(streamId);
                await connection.WriteFrameAsync(MakeDataFrame(streamId, DataBytes));

                byte[] headerBlock = new byte[256];
                int written = HPackEncoder.EncodeHeader(StaticAgeIndex, headerBlock);
                written += HPackEncoder.EncodeHeader(StaticSetCookieIndex, "one", HPackFlags.None, headerBlock.AsSpan(written));
                written += HPackEncoder.EncodeHeader(StaticAcceptEncodingIndex, headerBlock.AsSpan(written));
                written += HPackEncoder.EncodeHeader("set-cookie", "two", HPackFlags.NewIndexed, headerBlock.AsSpan(written));
                written += HPackEncoder.EncodeHeader(HPackEncoder.SmallestDynamicIndex, headerBlock.AsSpan(written));
                written += HPackEncoder.EncodeHeader("x-trailer", "kept", HPackFlags.None, headerBlock.AsSpan(written));
                await connection.WriteFrameAsync(new HeadersFrame(headerBlock.AsMemory(0, written), FrameFlags.EndHeaders | FrameFlags.EndStream, 0, 0, 0, streamId));
            });
        }

        [Fact]
        public async Task Http2GetAsync_TrailerHeaders_TrailingPseudoHeadersThrow()
        {
            using (Http2LoopbackServer server = Http2LoopbackServer.CreateServer())
            using (HttpClient client = CreateHttpClient())
            {
                Task<HttpResponseMessage> sendTask = client.GetAsync(server.Address);

                Http2LoopbackConnection connection = await server.EstablishConnectionAsync();

                int streamId = await connection.ReadRequestHeaderAsync();

                // Response header.
                await connection.SendDefaultResponseHeadersAsync(streamId);
                await connection.WriteFrameAsync(MakeDataFrame(streamId, DataBytes));
                // Additional trailing header frame with pseudo-headers again..
                await connection.SendResponseHeadersAsync(streamId, isTrailingHeader: false, headers: TrailingHeaders, endStream: true);

                await Assert.ThrowsAsync<HttpRequestException>(() => sendTask);
            }
        }
    }

    [ConditionalClass(typeof(HttpClientHandlerTestBase), nameof(IsHttp3Supported))]
    public sealed class SocketsHttpHandler_Http3_TrailingHeaders_Test : SocketsHttpHandler_TrailingHeaders_Test
    {
        public SocketsHttpHandler_Http3_TrailingHeaders_Test(ITestOutputHelper output) : base(output) { }
        protected override Version UseVersion => HttpVersion.Version30;

        protected override async Task AcceptConnectionAndSendResponseAsync(
            GenericLoopbackServer server,
            byte[] responseData,
            IList<HttpHeaderData> headers,
            IList<HttpHeaderData> trailers,
            SemaphoreSlim writeDataAgain = null)
        {
            await using Http3LoopbackConnection connection = (Http3LoopbackConnection)await server.EstablishGenericConnectionAsync();
            await using Http3LoopbackStream stream = await connection.AcceptRequestStreamAsync();
            _ = await stream.ReadRequestDataAsync();
            await stream.SendResponseHeadersAsync(statusCode: HttpStatusCode.OK, headers: headers);
            if (responseData.Length > 0)
            {
                await stream.SendResponseBodyAsync(responseData, isFinal: false);
            }

            if (writeDataAgain is not null)
            {
                // We were requested to wait and write more data.
                await writeDataAgain.WaitAsync();
                if (responseData.Length > 0)
                {
                    await stream.SendResponseBodyAsync(responseData, isFinal: false);
                }
            }

            await stream.SendResponseHeadersAsync(statusCode: null, headers: trailers);
            stream.Stream.CompleteWrites();
        }

        [Fact]
        public async Task GetAsync_IndexedForbiddenTrailingHeaders_Ignores()
        {
            const int StaticAgeIndex = 2;
            const int StaticSetCookieIndex = 14;
            const int StaticAcceptEncodingIndex = 31;

            await LoopbackServerFactory.CreateClientAndServerAsync(async uri =>
            {
                using HttpClient client = CreateHttpClient();
                using HttpResponseMessage response = await client.GetAsync(uri);

                Assert.Equal(UseVersion, response.Version);
                Assert.False(response.TrailingHeaders.NonValidated.Contains("age"));
                Assert.False(response.TrailingHeaders.NonValidated.Contains("set-cookie"));
                Assert.Equal(2, response.TrailingHeaders.NonValidated.Count);
                Assert.Equal("gzip, deflate, br", Assert.Single(response.TrailingHeaders.NonValidated["accept-encoding"]));
                Assert.Equal("kept", Assert.Single(response.TrailingHeaders.NonValidated["x-trailer"]));
            }, async server =>
            {
                await using Http3LoopbackConnection connection = (Http3LoopbackConnection)await server.EstablishGenericConnectionAsync();
                await using Http3LoopbackStream stream = await connection.AcceptRequestStreamAsync();
                _ = await stream.ReadRequestDataAsync();
                await stream.SendResponseHeadersAsync(statusCode: HttpStatusCode.OK);

                byte[] headerBlock = new byte[256];
                int written = QPackTestEncoder.EncodePrefix(headerBlock, requiredInsertCount: 0, deltaBase: 0);
                written += QPackTestEncoder.EncodeHeader(headerBlock.AsSpan(written), StaticAgeIndex);
                written += QPackTestEncoder.EncodeHeader(headerBlock.AsSpan(written), StaticSetCookieIndex);
                written += QPackTestEncoder.EncodeHeader(headerBlock.AsSpan(written), StaticSetCookieIndex, "one", valueEncoding: null);
                written += QPackTestEncoder.EncodeHeader(headerBlock.AsSpan(written), StaticAcceptEncodingIndex);
                written += QPackTestEncoder.EncodeHeader(headerBlock.AsSpan(written), "x-trailer", "kept", valueEncoding: null);
                await stream.SendFrameAsync(Http3LoopbackStream.HeadersFrame, headerBlock.AsMemory(0, written));
                stream.Stream.CompleteWrites();
            });
        }

        [Theory]
        [InlineData(false, HttpCompletionOption.ResponseContentRead)]
        [InlineData(false, HttpCompletionOption.ResponseHeadersRead)]
        [InlineData(true, HttpCompletionOption.ResponseContentRead)]
        [InlineData(true, HttpCompletionOption.ResponseHeadersRead)]
        public async Task GetAsync_TrailersWithoutServerStreamClosure_Success(bool emptyResponse, HttpCompletionOption httpCompletionOption)
        {
            SemaphoreSlim serverCompleted = new SemaphoreSlim(0);

            await LoopbackServerFactory.CreateClientAndServerAsync(async uri =>
            {
                HttpClientHandler handler = CreateHttpClientHandler();

                // Avoid drain timeout if CI is slow.
                GetUnderlyingSocketsHttpHandler(handler).ResponseDrainTimeout = TimeSpan.FromSeconds(10);
                using HttpClient client = CreateHttpClient(handler);

                using (HttpResponseMessage response = await client.GetAsync(uri, httpCompletionOption))
                {
                    if (httpCompletionOption == HttpCompletionOption.ResponseHeadersRead)
                    {
                        using Stream stream = await response.Content.ReadAsStreamAsync();
                        byte[] buffer = new byte[512];
                        // Consume the stream
                        while ((await stream.ReadAsync(buffer)) > 0) ;
                    }

                    Assert.Equal(TrailingHeaders.Count, response.TrailingHeaders.Count());
                }

                await serverCompleted.WaitAsync();
            },
            async server =>
            {
                try
                {
                    await using Http3LoopbackConnection connection = (Http3LoopbackConnection)await server.EstablishGenericConnectionAsync();
                    await using Http3LoopbackStream stream = await connection.AcceptRequestStreamAsync();
                    _ = await stream.ReadRequestDataAsync();

                    HttpHeaderData[] headers = emptyResponse ? [new HttpHeaderData("Content-Length", "0")] : null;

                    await stream.SendResponseHeadersAsync(statusCode: HttpStatusCode.OK, headers);
                    if (!emptyResponse)
                    {
                        await stream.SendResponseBodyAsync(new byte[16384], isFinal: false);
                    }

                    await stream.SendResponseHeadersAsync(statusCode: null, headers: TrailingHeaders);

                    // Small delay to make sure we do test if the client is waiting for EOS.
                    await Task.Delay(15);

                    await stream.DisposeAsync();
                    await stream.Stream.WritesClosed;
                }
                finally
                {
                    serverCompleted.Release();
                }
            }).WaitAsync(TimeSpan.FromSeconds(30));
        }
    }

    [SkipOnPlatform(TestPlatforms.Browser, "SocketsHttpHandler is not supported on Browser")]
    public sealed class SocketsHttpHandler_ChunkedEncodingParsing_Test : HttpClientHandlerTestBase
    {
        public SocketsHttpHandler_ChunkedEncodingParsing_Test(ITestOutputHelper output) : base(output) { }

        protected override Version UseVersion => HttpVersion.Version11;

        [Theory]
        [InlineData("4\r\ndata\r\n0\r\n\r\n")]
        [InlineData("4;chunkextension\r\ndata\r\n0\r\n\r\n")]
        [InlineData("4\r\ndata\r\n0\r\ntrailer: value\r\n\r\n")]
        public async Task GetAsync_ValidChunkedResponse_Succeeds(string chunkedBody)
        {
            await LoopbackServer.CreateClientAndServerAsync(async url =>
            {
                using HttpClient client = CreateHttpClient();
                using HttpResponseMessage response = await client.GetAsync(url);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Equal("data", await response.Content.ReadAsStringAsync());
            }, async server =>
            {
                await server.AcceptConnectionSendCustomResponseAndCloseAsync(
                    "HTTP/1.1 200 OK\r\n" +
                    "Connection: close\r\n" +
                    "Transfer-Encoding: chunked\r\n" +
                    "\r\n" +
                    chunkedBody);
            });
        }

        [Theory]
        // The chunked encoding grammar (RFC 9112) requires CRLF line endings. Unlike the status
        // line and headers, a lone LF terminator or a bare CR within the line is not permitted.
        [InlineData("4\ndata\r\n0\r\n\r\n")]              // Lone LF terminating the chunk size line
        [InlineData("4\r\ndata\n0\r\n\r\n")]              // Lone LF terminating the chunk data
        [InlineData("4\r\ndata\r\n0\n\r\n")]              // Lone LF terminating the last chunk size line
        [InlineData("4\rdata\r\n0\r\n\r\n")]              // Bare CR in the chunk size line
        [InlineData("4;chunk\rextension\r\ndata\r\n0\r\n\r\n")] // Bare CR in the chunk extension
        public async Task GetAsync_InvalidChunkLineEnding_ThrowsHttpRequestException(string chunkedBody)
        {
            await LoopbackServer.CreateClientAndServerAsync(async url =>
            {
                using HttpClient client = CreateHttpClient();
                HttpRequestException exception = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(url));
                Assert.Equal(HttpRequestError.InvalidResponse, exception.HttpRequestError);

                HttpIOException innerException = Assert.IsType<HttpIOException>(exception.InnerException);
                Assert.Equal(HttpRequestError.InvalidResponse, innerException.HttpRequestError);
            }, async server =>
            {
                await IgnoreExceptions(async () =>
                {
                    await server.AcceptConnectionSendCustomResponseAndCloseAsync(
                        "HTTP/1.1 200 OK\r\n" +
                        "Connection: close\r\n" +
                        "Transfer-Encoding: chunked\r\n" +
                        "\r\n" +
                        chunkedBody);
                });
            });
        }
    }

    public sealed class SocketsHttpHandler_HttpClientHandlerTest : HttpClientHandlerTest
    {
        public SocketsHttpHandler_HttpClientHandlerTest(ITestOutputHelper output) : base(output) { }

        [Theory]
        [InlineData("", HttpStatusCode.OK)]
        [InlineData(" ", HttpStatusCode.OK)]
        [InlineData("\t", HttpStatusCode.OK)]
        [InlineData(",", HttpStatusCode.OK)]
        [InlineData(" , , \t", HttpStatusCode.OK)]
        [InlineData("invalid", HttpStatusCode.OK)]
        [InlineData("", HttpStatusCode.Found)]
        [InlineData(",", HttpStatusCode.Found)]
        [SkipOnPlatform(TestPlatforms.Browser, "SocketsHttpHandler is not supported on Browser")]
        public async Task SendAsync_EmptyOrInvalidAltSvcHeader_Success(string altSvc, HttpStatusCode statusCode)
        {
            if (!PlatformDetection.IsTlsSupported)
            {
                return;
            }

            using HttpClientHandler handler = CreateHttpClientHandler();
            handler.AllowAutoRedirect = false;
            using HttpClient client = CreateHttpClient(handler);

            await LoopbackServer.CreateClientAndServerAsync(async uri =>
            {
                using HttpResponseMessage response = await client.GetAsync(uri);
                Assert.Equal(statusCode, response.StatusCode);
                Assert.Equal(HttpVersion.Version11, response.Version);
            },
            server => server.AcceptConnectionSendResponseAndCloseAsync(statusCode, $"Alt-Svc: {altSvc}\r\n"),
            new LoopbackServer.Options { UseSsl = true });
        }

        [Fact]
        public async Task SendAsync_UriWithNonDnsNonAsciiHost_Throws()
        {
            using HttpClient client = CreateHttpClient();

            HttpRequestMessage request = CreateRequest(HttpMethod.Get, new Uri($"http://hőst{new string('a', 60)}"), UseVersion);

            await Assert.ThrowsAsync<HttpRequestException>(() => client.SendAsync(TestAsync, request));
        }
    }

    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.IsNotBrowser))]
    public sealed class SocketsHttpHandlerTest_AutoRedirect : HttpClientHandlerTest_AutoRedirect
    {
        public SocketsHttpHandlerTest_AutoRedirect(ITestOutputHelper output) : base(output) { }
    }

    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.IsNotBrowser))]
    public sealed class SocketsHttpHandler_DefaultCredentialsTest : DefaultCredentialsTest
    {
        public SocketsHttpHandler_DefaultCredentialsTest(ITestOutputHelper output) : base(output) { }

        [Theory]
        [InlineData("Basic")]
        [InlineData("Digest")]
        public async Task SocketsHttpHandler_UseDefaultCredentials_OneRequestForBasicAndDigestAuth(string authType)
        {
            await LoopbackServerFactory.CreateClientAndServerAsync(
                async url =>
                {
                    using (var handler = new SocketsHttpHandler())
                    using (var invoker = new HttpMessageInvoker(handler))
                    {
                        handler.Credentials = CredentialCache.DefaultCredentials;
                        var request = new HttpRequestMessage(HttpMethod.Get, url);
                        var response = await invoker.SendAsync(request, CancellationToken.None);
                        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
                    }
                },
                async server =>
                {
                    var responseHeader = new[] { new HttpHeaderData("WWW-Authenticate", $"{authType} realm=\"Test Realm\"") };
                    await server.HandleRequestAsync(HttpStatusCode.Unauthorized, responseHeader);
                }
            );
        }
    }

    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.IsNotBrowser))]
    public sealed class SocketsHttpHandler_IdnaProtocolTests : IdnaProtocolTests
    {
        public SocketsHttpHandler_IdnaProtocolTests(ITestOutputHelper output) : base(output) { }
    }

    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.IsNotBrowser))]
    public sealed class SocketsHttpHandlerTest_RequestRetry : HttpClientHandlerTest_RequestRetry
    {
        public SocketsHttpHandlerTest_RequestRetry(ITestOutputHelper output) : base(output) { }
    }

    [SkipOnPlatform(TestPlatforms.Browser, "UseCookies is not supported on Browser")]
    public sealed class SocketsHttpHandlerTest_Cookies : HttpClientHandlerTest_Cookies
    {
        public SocketsHttpHandlerTest_Cookies(ITestOutputHelper output) : base(output) { }
    }

    [SkipOnPlatform(TestPlatforms.Browser, "UseCookies is not supported on Browser")]
    public sealed class SocketsHttpHandlerTest_Cookies_Http11 : HttpClientHandlerTest_Cookies_Http11
    {
        public SocketsHttpHandlerTest_Cookies_Http11(ITestOutputHelper output) : base(output) { }
    }

    [ConditionalClass(typeof(SocketsHttpHandler), nameof(SocketsHttpHandler.IsSupported))]
    public sealed class SocketsHttpHandler_HttpClientHandler_Http11_Cancellation_Test : SocketsHttpHandler_Cancellation_Test
    {
        public SocketsHttpHandler_HttpClientHandler_Http11_Cancellation_Test(ITestOutputHelper output) : base(output) { }

        [Fact]
        public void ConnectTimeout_Default()
        {
            using (var handler = new SocketsHttpHandler())
            {
                Assert.Equal(Timeout.InfiniteTimeSpan, handler.ConnectTimeout);
            }
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-2)]
        [InlineData(int.MaxValue + 1L)]
        public void ConnectTimeout_InvalidValues(long ms)
        {
            using (var handler = new SocketsHttpHandler())
            {
                Assert.Throws<ArgumentOutOfRangeException>(() => handler.ConnectTimeout = TimeSpan.FromMilliseconds(ms));
            }
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(1)]
        [InlineData(int.MaxValue - 1)]
        [InlineData(int.MaxValue)]
        public void ConnectTimeout_ValidValues_Roundtrip(long ms)
        {
            using (var handler = new SocketsHttpHandler())
            {
                handler.ConnectTimeout = TimeSpan.FromMilliseconds(ms);
                Assert.Equal(TimeSpan.FromMilliseconds(ms), handler.ConnectTimeout);
            }
        }

        [Fact]
        public async Task ConnectTimeout_SetAfterUse_Throws()
        {
            using (var handler = new SocketsHttpHandler())
            using (HttpClient client = CreateHttpClient(handler))
            {
                handler.ConnectTimeout = TimeSpan.FromMilliseconds(int.MaxValue);
                await Assert.ThrowsAnyAsync<Exception>(() => client.GetAsync(InvalidUri));
                Assert.Equal(TimeSpan.FromMilliseconds(int.MaxValue), handler.ConnectTimeout);
                Assert.Throws<InvalidOperationException>(() => handler.ConnectTimeout = TimeSpan.FromMilliseconds(1));
            }
        }

        [Fact]
        public void Expect100ContinueTimeout_Default()
        {
            using (var handler = new SocketsHttpHandler())
            {
                Assert.Equal(TimeSpan.FromSeconds(1), handler.Expect100ContinueTimeout);
            }
        }

        [Theory]
        [InlineData(-2)]
        [InlineData(int.MaxValue + 1L)]
        public void Expect100ContinueTimeout_InvalidValues(long ms)
        {
            using (var handler = new SocketsHttpHandler())
            {
                Assert.Throws<ArgumentOutOfRangeException>(() => handler.Expect100ContinueTimeout = TimeSpan.FromMilliseconds(ms));
            }
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(1)]
        [InlineData(int.MaxValue - 1)]
        [InlineData(int.MaxValue)]
        public void Expect100ContinueTimeout_ValidValues_Roundtrip(long ms)
        {
            using (var handler = new SocketsHttpHandler())
            {
                handler.Expect100ContinueTimeout = TimeSpan.FromMilliseconds(ms);
                Assert.Equal(TimeSpan.FromMilliseconds(ms), handler.Expect100ContinueTimeout);
            }
        }

        [Fact]
        public async Task Expect100ContinueTimeout_SetAfterUse_Throws()
        {
            using (var handler = new SocketsHttpHandler())
            using (HttpClient client = CreateHttpClient(handler))
            {
                handler.Expect100ContinueTimeout = TimeSpan.FromMilliseconds(int.MaxValue);
                await Assert.ThrowsAnyAsync<Exception>(() => client.GetAsync(InvalidUri));
                Assert.Equal(TimeSpan.FromMilliseconds(int.MaxValue), handler.Expect100ContinueTimeout);
                Assert.Throws<InvalidOperationException>(() => handler.Expect100ContinueTimeout = TimeSpan.FromMilliseconds(1));
            }
        }
    }

    public abstract class SocketsHttpHandler_HttpClientHandler_MaxResponseHeadersLength : HttpClientHandler_MaxResponseHeadersLength_Test
    {
        public SocketsHttpHandler_HttpClientHandler_MaxResponseHeadersLength(ITestOutputHelper output) : base(output) { }

        [Fact]
        public async Task ServerAdvertisedMaxHeaderListSize_IsHonoredByClient()
        {
            if (UseVersion.Major == 1)
            {
                // HTTP/1.X doesn't have a concept of SETTINGS_MAX_HEADER_LIST_SIZE.
                return;
            }

            // On HTTP/3 there is no synchronization between regular requests and the acknowledgement of the SETTINGS frame.
            // Retry the test with increasing delays to give the client connection a chance to observe the settings.
            int retry = 0;
            await RetryHelper.ExecuteAsync(async () =>
            {
                retry++;

                const int Limit = 10_000;

                using HttpClientHandler handler = CreateHttpClientHandler();
                using HttpClient client = CreateHttpClient(handler);

                // We want to test that the client remembered the setting it received from the previous connection.
                // To do this, we trick the client into using the same HttpConnectionPool for both server connections.
                // We only have control over the ConnectCallback on HTTP/2.
                bool fakeRequestHost = UseVersion.Major == 2;
                Uri lastServerUri = null;

                GetUnderlyingSocketsHttpHandler(handler).ConnectCallback = async (context, ct) =>
                {
                    Assert.Equal("foo", context.DnsEndPoint.Host);

                    return await DefaultConnectCallback(new DnsEndPoint(lastServerUri.IdnHost, lastServerUri.Port), ct);
                };

                TaskCompletionSource waitingForLastRequest = new(TaskCreationOptions.RunContinuationsAsynchronously);

                await LoopbackServerFactory.CreateClientAndServerAsync(async uri =>
                {
                    if (fakeRequestHost)
                    {
                        lastServerUri = uri;
                        uri = new UriBuilder(uri) { Host = "foo", Port = 42 }.Uri;
                    }

                    // Send a dummy request to ensure the SETTINGS frame has been received.
                    Assert.Equal("Hello world", await client.GetStringAsync(uri));

                    if (retry > 1)
                    {
                        // Give the client HTTP/3 connection a chance to observe the SETTINGS frame.
                        await Task.Delay(100 * retry);
                    }

                    HttpRequestMessage request = CreateRequest(HttpMethod.Get, uri, UseVersion, exactVersion: true);
                    request.Headers.Add("Foo", new string('a', Limit));

                    Exception ex = await Assert.ThrowsAsync<HttpRequestException>(() => client.SendAsync(request));
                    Assert.Contains(Limit.ToString(), ex.Message);

                    request = CreateRequest(HttpMethod.Get, uri, UseVersion, exactVersion: true);
                    for (int i = 0; i < Limit / 40; i++)
                    {
                        request.Headers.Add($"Foo-{i}", "");
                    }

                    ex = await Assert.ThrowsAsync<HttpRequestException>(() => client.SendAsync(request));
                    Assert.Contains(Limit.ToString(), ex.Message);

                    await waitingForLastRequest.Task.WaitAsync(TimeSpan.FromSeconds(10));

                    // Ensure that the connection is still usable for requests that don't hit the limit.
                    Assert.Equal("Hello world", await client.GetStringAsync(uri));
                },
                async server =>
                {
                    var setting = new SettingsEntry { SettingId = SettingId.MaxHeaderListSize, Value = Limit };

                    await using GenericLoopbackConnection connection = UseVersion.Major == 2
                        ? await ((Http2LoopbackServer)server).EstablishConnectionAsync(setting)
                        : await ((Http3LoopbackServer)server).EstablishConnectionAsync(setting);

                    await connection.ReadRequestDataAsync();
                    await connection.SendResponseAsync(content: "Hello world");

                    // On HTTP/3, the client will establish a request stream before buffering the headers.
                    // Swallow two streams to account for the client creating and closing them before reporting the error.
                    if (connection is Http3LoopbackConnection http3Connection)
                    {
                        await http3Connection.AcceptRequestStreamAsync().WaitAsync(TimeSpan.FromSeconds(10));
                        await http3Connection.AcceptRequestStreamAsync().WaitAsync(TimeSpan.FromSeconds(10));
                    }

                    waitingForLastRequest.SetResult();

                    // HandleRequestAsync will close the connection
                    await connection.HandleRequestAsync(content: "Hello world");

                    if (UseVersion.Major == 3)
                    {
                        await ((Http3LoopbackConnection)connection).ShutdownAsync();
                    }
                });

                if (fakeRequestHost)
                {
                    await LoopbackServerFactory.CreateClientAndServerAsync(async uri =>
                    {
                        lastServerUri = uri;
                        uri = new UriBuilder(uri) { Host = "foo", Port = 42 }.Uri;

                        HttpRequestMessage request = CreateRequest(HttpMethod.Get, uri, UseVersion, exactVersion: true);
                        request.Headers.Add("Foo", new string('a', Limit));

                        Exception ex = await Assert.ThrowsAsync<HttpRequestException>(() => client.SendAsync(request));
                        Assert.Contains(Limit.ToString(), ex.Message);

                        // Ensure that the connection is still usable for requests that don't hit the limit.
                        Assert.Equal("Hello world", await client.GetStringAsync(uri));
                    },
                    async server =>
                    {
                        await server.HandleRequestAsync(content: "Hello world");
                    });
                }
            }, maxAttempts: UseVersion.Major == 3 ? 5 : 1);
        }
    }

    [ConditionalClass(typeof(SocketsHttpHandler), nameof(SocketsHttpHandler.IsSupported))]
    public sealed class SocketsHttpHandler_HttpClientHandler_MaxResponseHeadersLength_Http11 : SocketsHttpHandler_HttpClientHandler_MaxResponseHeadersLength
    {
        public SocketsHttpHandler_HttpClientHandler_MaxResponseHeadersLength_Http11(ITestOutputHelper output) : base(output) { }

        [Theory]
        [InlineData(null, 63 * 1024)]
        [InlineData(null, 65 * 1024)]
        [InlineData(1, 100)]
        [InlineData(1, 1024)]
        public async Task LargeStatusLine_ThrowsException(int? maxResponseHeadersLength, int statusLineLengthEstimate)
        {
            await LoopbackServer.CreateClientAndServerAsync(async uri =>
            {
                using HttpClientHandler handler = CreateHttpClientHandler();

                if (maxResponseHeadersLength.HasValue)
                {
                    handler.MaxResponseHeadersLength = maxResponseHeadersLength.Value;
                }

                using HttpClient client = CreateHttpClient(handler);

                if (statusLineLengthEstimate < handler.MaxResponseHeadersLength * 1024L)
                {
                    await client.GetAsync(uri);
                }
                else
                {
                    Exception e = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(uri));
                    if (!IsWinHttpHandler)
                    {
                        Assert.Contains((handler.MaxResponseHeadersLength * 1024).ToString(), e.ToString());
                    }
                }
            },
            async server =>
            {
                try
                {
                    await server.AcceptConnectionSendCustomResponseAndCloseAsync($"HTTP/1.1 200 OK{new string('a', statusLineLengthEstimate)}\r\n\r\n");
                }
                catch { }
            });
        }

        public static IEnumerable<object[]> TripleBoolValues() =>
            from trailing in BoolValues
            from async in BoolValues
            from lineFolds in BoolValues
            select new object[] { trailing, async, lineFolds };

        private delegate int StreamReadSpanDelegate(Span<byte> buffer);

        [ConditionalTheory]
        [MemberData(nameof(TripleBoolValues))]
        public async Task LargeHeaders_TrickledOverTime_ProcessedEfficiently(bool trailingHeaders, bool async, bool lineFolds)
        {
            if (!async && !PlatformDetection.IsMultithreadingSupported)
            {
                throw new SkipTestException("Synchronous Send requires multithreading.");
            }

            if (PlatformDetection.Is32BitProcess)
            {
                // https://github.com/dotnet/runtime/issues/77474
                // https://github.com/dotnet/runtime/issues/137888
                throw new SkipTestException("This test runs out of memory on 32-bit devices");
            }

            Memory<byte> responsePrefix = Encoding.ASCII.GetBytes(trailingHeaders
                ? "HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n0\r\nLong-Header: "
                : "HTTP/1.1 200 OK\r\nContent-Length: 0\r\nLong-Header: ");

            bool streamDisposed = false;
            bool responseComplete = false;
            int readCount = 0;
            int fastFillLength = 64 * 1024 * 1024; // 64 MB

            StreamReadSpanDelegate readFunc = buffer =>
            {
                if (streamDisposed)
                {
                    throw new ObjectDisposedException("Foo");
                }

                if (responseComplete)
                {
                    return 0;
                }

                if (!responsePrefix.IsEmpty)
                {
                    int toCopy = Math.Min(responsePrefix.Length, buffer.Length);
                    responsePrefix.Span.Slice(0, toCopy).CopyTo(buffer);
                    responsePrefix = responsePrefix.Slice(toCopy);
                    return toCopy;
                }

                if (fastFillLength > 0)
                {
                    int toFill = Math.Min(fastFillLength, buffer.Length);
                    buffer.Slice(0, toFill).Fill((byte)'a');
                    fastFillLength -= toFill;
                    if (lineFolds)
                    {
                        for (int i = 0; i < toFill / 10; i++)
                        {
                            buffer[i * 10 + 8] = (byte)'\n';
                            buffer[i * 10 + 9] = (byte)' ';
                        }
                    }
                    return toFill;
                }

                if (++readCount < 500_000)
                {
                    // Slowly trickle data over 500 thousand read calls.
                    // If the implementation scans the whole buffer after every read, it will have to sift through 32 TB of data.
                    // As that is not achievable on current hardware within the PassingTestTimeout window, the test would fail.
                    if (lineFolds && readCount % 10 == 0)
                    {
                        buffer[0] = (byte)'\n';
                        buffer[1] = (byte)' ';
                        return 2;
                    }
                    else
                    {
                        buffer[0] = (byte)'a';
                        return 1;
                    }
                }

                responseComplete = true;

                Debug.Assert(buffer.Length >= 4);
                return Encoding.ASCII.GetBytes("\r\n\r\n", buffer);
            };

            var responseStream = new DelegateDelegatingStream(Stream.Null)
            {
                ReadAsyncMemoryFunc = (memory, _) => new ValueTask<int>(readFunc(memory.Span)),
                ReadFunc = (array, offset, length) => readFunc(array.AsSpan(offset, length)),
                ReadSpanFunc = buffer => readFunc(buffer),
                DisposeFunc = _ => streamDisposed = true
            };

            using var client = new HttpClient(new SocketsHttpHandler
            {
                ConnectCallback = (_, _) => new ValueTask<Stream>(responseStream),
                MaxResponseHeadersLength = 1024 * 1024 // 1 GB
            })
            {
                Timeout = TestHelper.PassingTestTimeout
            };

            var request = new HttpRequestMessage(HttpMethod.Get, "http://foo");

            using HttpResponseMessage response = async
                ? await client.SendAsync(request)
                : client.Send(request);

            response.EnsureSuccessStatusCode();

            HttpHeaders headers = trailingHeaders
                ? response.TrailingHeaders
                : response.Headers;
            Assert.True(headers.NonValidated.Contains("Long-Header"));
        }
    }

    [ConditionalClass(typeof(SocketsHttpHandler), nameof(SocketsHttpHandler.IsSupported))]
    public sealed class SocketsHttpHandler_HttpClientHandler_MaxResponseHeadersLength_Http2 : SocketsHttpHandler_HttpClientHandler_MaxResponseHeadersLength
    {
        public SocketsHttpHandler_HttpClientHandler_MaxResponseHeadersLength_Http2(ITestOutputHelper output) : base(output) { }
        protected override Version UseVersion => HttpVersion.Version20;
    }

    [ConditionalClass(typeof(HttpClientHandlerTestBase), nameof(IsHttp3Supported))]
    public sealed class SocketsHttpHandler_HttpClientHandler_MaxResponseHeadersLength_Http3 : SocketsHttpHandler_HttpClientHandler_MaxResponseHeadersLength
    {
        public SocketsHttpHandler_HttpClientHandler_MaxResponseHeadersLength_Http3(ITestOutputHelper output) : base(output) { }
        protected override Version UseVersion => HttpVersion.Version30;
    }

    [SkipOnPlatform(TestPlatforms.Browser, "Socket is not supported on Browser")]
    public sealed class SocketsHttpHandler_HttpClientHandler_Authentication_Test : HttpClientHandler_Authentication_Test
    {
        public SocketsHttpHandler_HttpClientHandler_Authentication_Test(ITestOutputHelper output) : base(output) { }
    }

    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.IsNotBrowser))]
    public sealed class SocketsHttpHandler_ConnectionUpgrade_Test : HttpClientHandlerTestBase
    {
        public SocketsHttpHandler_ConnectionUpgrade_Test(ITestOutputHelper output) : base(output) { }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))] // Uses synchronous I/O on the upgraded stream.
        public async Task UpgradeConnection_ReturnsReadableAndWritableStream()
        {
            await LoopbackServer.CreateServerAsync(async (server, url) =>
            {
                using (HttpClient client = CreateHttpClient())
                {
                    // We need to use ResponseHeadersRead here, otherwise we will hang trying to buffer the response body.
                    Task<HttpResponseMessage> getResponseTask = client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
                    await server.AcceptConnectionAsync(async (LoopbackServer.Connection connection) =>
                    {
                        Task<List<string>> serverTask = connection.ReadRequestHeaderAndSendCustomResponseAsync($"HTTP/1.1 101 Switching Protocols\r\nDate: {DateTimeOffset.UtcNow:R}\r\n\r\n");

                        await TestHelper.WhenAllCompletedOrAnyFailed(getResponseTask, serverTask);

                        using (Stream clientStream = await (await getResponseTask).Content.ReadAsStreamAsync(TestAsync))
                        {
                            // Boolean properties returning correct values
                            Assert.True(clientStream.CanWrite);
                            Assert.True(clientStream.CanRead);
                            Assert.False(clientStream.CanSeek);

                            // Not supported operations
                            Assert.Throws<NotSupportedException>(() => clientStream.Length);
                            Assert.Throws<NotSupportedException>(() => clientStream.Position);
                            Assert.Throws<NotSupportedException>(() => clientStream.Position = 0);
                            Assert.Throws<NotSupportedException>(() => clientStream.Seek(0, SeekOrigin.Begin));
                            Assert.Throws<NotSupportedException>(() => clientStream.SetLength(0));

                            // Invalid arguments
                            var nonWritableStream = new MemoryStream(new byte[1], false);
                            var disposedStream = new MemoryStream();
                            disposedStream.Dispose();
                            Assert.Throws<ArgumentNullException>(() => clientStream.CopyTo(null));
                            Assert.Throws<ArgumentOutOfRangeException>(() => clientStream.CopyTo(Stream.Null, 0));
                            Assert.Throws<ArgumentNullException>(() => { clientStream.CopyToAsync(null, 100, default); });
                            Assert.Throws<ArgumentOutOfRangeException>(() => { clientStream.CopyToAsync(Stream.Null, 0, default); });
                            Assert.Throws<ArgumentOutOfRangeException>(() => { clientStream.CopyToAsync(Stream.Null, -1, default); });
                            Assert.Throws<NotSupportedException>(() => { clientStream.CopyToAsync(nonWritableStream, 100, default); });
                            Assert.Throws<ObjectDisposedException>(() => { clientStream.CopyToAsync(disposedStream, 100, default); });
                            Assert.Throws<ArgumentNullException>(() => clientStream.Read(null, 0, 100));
                            Assert.Throws<ArgumentOutOfRangeException>(() => clientStream.Read(new byte[1], -1, 1));
                            Assert.ThrowsAny<ArgumentException>(() => clientStream.Read(new byte[1], 2, 1));
                            Assert.Throws<ArgumentOutOfRangeException>(() => clientStream.Read(new byte[1], 0, -1));
                            Assert.ThrowsAny<ArgumentException>(() => clientStream.Read(new byte[1], 0, 2));
                            Assert.Throws<ArgumentNullException>(() => clientStream.BeginRead(null, 0, 100, null, null));
                            Assert.Throws<ArgumentOutOfRangeException>(() => clientStream.BeginRead(new byte[1], -1, 1, null, null));
                            Assert.ThrowsAny<ArgumentException>(() => clientStream.BeginRead(new byte[1], 2, 1, null, null));
                            Assert.Throws<ArgumentOutOfRangeException>(() => clientStream.BeginRead(new byte[1], 0, -1, null, null));
                            Assert.ThrowsAny<ArgumentException>(() => clientStream.BeginRead(new byte[1], 0, 2, null, null));
                            Assert.Throws<ArgumentNullException>(() => clientStream.EndRead(null));
                            Assert.Throws<ArgumentNullException>(() => { clientStream.ReadAsync(null, 0, 100, default); });
                            Assert.Throws<ArgumentOutOfRangeException>(() => { clientStream.ReadAsync(new byte[1], -1, 1, default); });
                            Assert.ThrowsAny<ArgumentException>(() => { clientStream.ReadAsync(new byte[1], 2, 1, default); });
                            Assert.Throws<ArgumentOutOfRangeException>(() => { clientStream.ReadAsync(new byte[1], 0, -1, default); });
                            Assert.ThrowsAny<ArgumentException>(() => { clientStream.ReadAsync(new byte[1], 0, 2, default); });

                            // Validate writing APIs on clientStream

                            clientStream.WriteByte((byte)'!');
                            clientStream.Write("\r\n"u8.ToArray(), 0, 2);
                            Assert.Equal("!", await connection.ReadLineAsync());

                            clientStream.Write("hello\r\n"u8);
                            Assert.Equal("hello", await connection.ReadLineAsync());

                            await clientStream.WriteAsync("world\r\n"u8.ToArray(), 0, 7);
                            Assert.Equal("world", await connection.ReadLineAsync());

                            await clientStream.WriteAsync(new Memory<byte>("and\r\n"u8.ToArray(), 0, 5));
                            Assert.Equal("and", await connection.ReadLineAsync());

                            await Task.Factory.FromAsync(clientStream.BeginWrite, clientStream.EndWrite, "beyond\r\n"u8.ToArray(), 0, 8, null);
                            Assert.Equal("beyond", await connection.ReadLineAsync());

                            clientStream.Flush();
                            await clientStream.FlushAsync();

                            // Validate reading APIs on clientStream
                            await connection.Stream.WriteAsync("abcdefghijklmnopqrstuvwxyz"u8.ToArray());
                            var buffer = new byte[1];

                            Assert.Equal('a', clientStream.ReadByte());

                            Assert.Equal(1, clientStream.Read(buffer, 0, 1));
                            Assert.Equal((byte)'b', buffer[0]);

                            Assert.Equal(1, clientStream.Read(new Span<byte>(buffer, 0, 1)));
                            Assert.Equal((byte)'c', buffer[0]);

                            Assert.Equal(1, await clientStream.ReadAsync(buffer, 0, 1));
                            Assert.Equal((byte)'d', buffer[0]);

                            Assert.Equal(1, await clientStream.ReadAsync(new Memory<byte>(buffer, 0, 1)));
                            Assert.Equal((byte)'e', buffer[0]);

                            Assert.Equal(1, await Task.Factory.FromAsync(clientStream.BeginRead, clientStream.EndRead, buffer, 0, 1, null));
                            Assert.Equal((byte)'f', buffer[0]);

                            var ms = new MemoryStream();
                            Task copyTask = clientStream.CopyToAsync(ms);

                            string bigString = string.Concat(Enumerable.Repeat("abcdefghijklmnopqrstuvwxyz", 1000));
                            Task lotsOfDataSent = connection.SendResponseAsync(Encoding.ASCII.GetBytes(bigString));
                            await connection.Socket.ShutdownAsync(SocketShutdown.Send);
                            await copyTask;
                            await lotsOfDataSent;
                            Assert.Equal("ghijklmnopqrstuvwxyz" + bigString, Encoding.ASCII.GetString(ms.ToArray()));
                        }
                    });
                }
            });
        }
    }

    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.IsNotBrowser))]
    public sealed class SocketsHttpHandler_Connect_Test : HttpClientHandler_Connect_Test
    {
        public SocketsHttpHandler_Connect_Test(ITestOutputHelper output) : base(output) { }
    }

    [SkipOnPlatform(TestPlatforms.Browser, "Socket is not supported on Browser")]
    public sealed class SocketsHttpHandler_HttpClientHandler_ConnectionPooling_Test : HttpClientHandlerTestBase
    {
        public SocketsHttpHandler_HttpClientHandler_ConnectionPooling_Test(ITestOutputHelper output) : base(output) { }

        // Invariant the idle-aware transport depends on: once the read-ahead has completed, a failed attempt to return
        // ownership must leave the status Completed, so that disposal never treats the consumed read-ahead as pending.
        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsNotNativeAot))]
        public async Task ReadAhead_FailedOwnershipReturnAfterCompletion_KeepsStatusCompleted()
        {
            using var handler = new SocketsHttpHandler { UseProxy = false, MaxConnectionsPerServer = 1 };
            using var client = new HttpClient(handler);

            await LoopbackServer.CreateServerAsync(async (server, uri) =>
            {
                Task<HttpResponseMessage> first = client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead);
                await using LoopbackServer.Connection peer = await server.EstablishConnectionAsync();
                await peer.ReadRequestHeaderAndSendResponseAsync(content: "first");
                using HttpResponseMessage response = await first;
                using Stream body = await response.Content.ReadAsStreamAsync();

                // There is no public synchronization point between reserving a connection for a waiter
                // and returning it when signaling the waiter fails. Drive those transitions on the real entry.
                const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
                object connection = body.GetType().GetField("_connection", fields)!.GetValue(body)!;
                Type type = connection.GetType();
                object pool = type.GetField("_pool", fields)!.GetValue(connection)!;
                object idle = pool.GetType().GetField("_http11Connections", fields)!.GetValue(pool)!;
                await body.CopyToAsync(Stream.Null);

                bool Invoke(string method) => (bool)type.GetMethod(method)!.Invoke(connection, null)!;
                object[] entry = { null };
                Assert.True((bool)idle.GetType().GetMethod("TryPop")!.Invoke(idle, entry)!);
                Assert.Same(connection, entry[0]);

                using ((IDisposable)connection)
                {
                    Assert.True(Invoke("CheckUsabilityOnScavenge"));
                    Assert.True(Invoke("TryOwnScavengingTaskCompletion"));
                    Assert.True(Invoke("TryReturnScavengingTaskCompletionOwnership")); // Still pending.
                    Assert.True(Invoke("TryOwnScavengingTaskCompletion"));

                    var read = (ValueTask<int>)type.GetField("_readAheadTask", fields)!.GetValue(connection)!;
                    await peer.DisposeAsync();
                    // Observe completion without consuming the ValueTask: the failed return must do that itself.
                    Assert.True(SpinWait.SpinUntil(() => read.IsCompleted, TestHelper.PassingTestTimeout));
                    FieldInfo status = type.GetField("_readAheadTaskStatus", fields)!;
                    int completed = (int)status.GetValue(connection)!;
                    Assert.False(Invoke("TryReturnScavengingTaskCompletionOwnership"));
                    Assert.Equal(completed, (int)status.GetValue(connection)!);
                }

                Task<string> second = client.GetStringAsync(uri);
                await server.AcceptConnectionSendResponseAndCloseAsync(content: "second");
                Assert.Equal("second", await second);
            }).WaitAsync(TestHelper.PassingTestTimeout);
        }

        [Fact]
        public async Task MultipleIterativeRequests_SameConnectionReused()
        {
            using (HttpClient client = CreateHttpClient())
            using (var listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
            {
                listener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
                listener.Listen(1);
                var ep = (IPEndPoint)listener.LocalEndPoint;
                var uri = new Uri($"http://{ep.Address}:{ep.Port}/");

                string responseBody =
                    "HTTP/1.1 200 OK\r\n" +
                    $"Date: {DateTimeOffset.UtcNow:R}\r\n" +
                    "Content-Length: 0\r\n" +
                    "\r\n";

                Task<string> firstRequest = client.GetStringAsync(uri);
                using (Socket server = await listener.AcceptAsync())
                using (var serverStream = new NetworkStream(server, ownsSocket: false))
                using (var serverReader = new StreamReader(serverStream))
                {
                    while (!string.IsNullOrWhiteSpace(await serverReader.ReadLineAsync())) ;
                    await server.SendAsync(new ArraySegment<byte>(Encoding.ASCII.GetBytes(responseBody)), SocketFlags.None);
                    await firstRequest;

                    Task<Socket> secondAccept = listener.AcceptAsync(); // shouldn't complete

                    Task<string> additionalRequest = client.GetStringAsync(uri);
                    while (!string.IsNullOrWhiteSpace(await serverReader.ReadLineAsync())) ;
                    await server.SendAsync(new ArraySegment<byte>(Encoding.ASCII.GetBytes(responseBody)), SocketFlags.None);
                    await additionalRequest;

                    Assert.False(secondAccept.IsCompleted, $"Second accept should never complete");
                }
            }
        }

        [OuterLoop("Waits for the connection pool maintenance timer to fire.")]
        [Fact]
        public async Task ShouldEvictConnection_ConnectionKeptBusy_StillEvaluatedWhenReturnedToPool()
        {
            var connectionEvaluated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            using var handler = new SocketsHttpHandler
            {
                // A single pooled connection means concurrent requests queue behind it, so the connection is handed
                // straight from one request to the next and never sits idle on the pool's idle stack where the
                // maintenance pass could evaluate it. Eviction therefore has to be triggered from the connection-return
                // path. Lifetime is infinite, and a 4s idle timeout drives the maintenance timer to fire roughly once a second.
                MaxConnectionsPerServer = 1,
                PooledConnectionLifetime = Timeout.InfiniteTimeSpan,
                PooledConnectionIdleTimeout = TimeSpan.FromSeconds(4),
            };

            handler.ShouldEvictConnection = (context, _) =>
            {
                connectionEvaluated.TrySetResult();
                return Task.FromResult(false); // Don't evict; we only need to observe that it gets evaluated.
            };

            using HttpClient client = new HttpClient(handler);

            await LoopbackServer.CreateServerAsync(async (server, uri) =>
            {
                using var stop = new CancellationTokenSource();

                // Keep the single connection continuously busy with overlapping requests so there is always one queued
                // when the connection is returned, leaving it no opportunity to become idle.
                Task[] clientLoops = Enumerable.Range(0, 3).Select(_ => Task.Run(async () =>
                {
                    while (!stop.IsCancellationRequested)
                    {
                        try { await client.GetStringAsync(uri, stop.Token); }
                        catch { }
                    }
                })).ToArray();

                Task serverLoop = server.AcceptConnectionAsync(async connection =>
                {
                    try
                    {
                        while (!stop.IsCancellationRequested)
                        {
                            await connection.ReadRequestHeaderAndSendResponseAsync(content: "hello");
                            await Task.Delay(10, stop.Token); // Throttle the loop so the test doesn't spin the CPU while waiting for the callback.
                        }
                    }
                    catch { } // The connection is torn down during cleanup.
                });

                // The connection is never idle during a maintenance pass, so it can only be evaluated when it is
                // returned to the pool between requests. Without that path the callback would never run here.
                await connectionEvaluated.Task.WaitAsync(TestHelper.PassingTestTimeout);

                stop.Cancel();
                await Task.WhenAny(Task.WhenAll(clientLoops), Task.Delay(TimeSpan.FromSeconds(10)));
                await Task.WhenAny(serverLoop, Task.Delay(TimeSpan.FromSeconds(10)));
            });
        }

        [OuterLoop("Waits for the connection pool maintenance timer to fire.")]
        [Fact]
        public async Task ShouldEvictConnection_ProxyConnection_DnsEndPointHasProxyHostAndPort()
        {
            using LoopbackProxyServer proxyServer = LoopbackProxyServer.Create();

            SocketsHttpConnectionEvictionContext capturedContext = null;
            var callbackInvoked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            using var handler = new SocketsHttpHandler
            {
                Proxy = new WebProxy(proxyServer.Uri),
                PooledConnectionLifetime = Timeout.InfiniteTimeSpan,
                PooledConnectionIdleTimeout = TimeSpan.FromSeconds(4),
            };

            handler.ShouldEvictConnection = (context, _) =>
            {
                capturedContext ??= context;
                callbackInvoked.TrySetResult();
                return Task.FromResult(false);
            };

            using HttpClient client = new HttpClient(handler);

            await LoopbackServer.CreateServerAsync(async (server, uri) =>
            {
                // A plain (non-secure, non-tunneled) HTTP request through a proxy uses HttpConnectionKind.Proxy, whose
                // pooled connection targets the proxy itself. The proxy forwards the request to the loopback server.
                Task<string> request = client.GetStringAsync(uri);
                await server.AcceptConnectionAsync(async connection =>
                {
                    // Keep-alive response (no "Connection: close") so the client pools the connection to the proxy.
                    await connection.ReadRequestHeaderAndSendResponseAsync(content: "hello");
                });
                Assert.Equal("hello", await request);

                // The idle proxy connection is evaluated by the maintenance pass.
                await callbackInvoked.Task.WaitAsync(TestHelper.PassingTestTimeout);

                Assert.NotNull(capturedContext);
                // A forwarding proxy connection targets the proxy itself, so the context reports the proxy's host and port.
                Assert.Equal(proxyServer.Uri.IdnHost, capturedContext.DnsEndPoint.Host);
                Assert.Equal(proxyServer.Uri.Port, capturedContext.DnsEndPoint.Port);
                // The reported version reflects the request that used the connection, not the proxy hop. A plain
                // forwarding proxy connection speaks HTTP/1.1, which is also what the request used here.
                Assert.Equal(HttpVersion.Version11, capturedContext.HttpVersion);
            });
        }

        [OuterLoop("Waits for the connection pool maintenance timer to fire.")]
        [Fact]
        public async Task ShouldEvictConnection_MultipleConnectionsBlockInCallback_AllStillEvaluated()
        {
            // The eviction callback is invoked as fire-and-forget, so a callback that blocks (or is slow) for one
            // connection must not prevent the pool from invoking the callback for the other pooled connections.
            var callbackConnectionIds = new ConcurrentDictionary<long, byte>();
            var bothCallbacksEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseCallbacks = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            using var handler = new SocketsHttpHandler
            {
                // Keep the maintenance timer on its minimum cadence (setting the eviction callback shortens it) while
                // preventing idle/lifetime scavenging from removing either connection while we wait for both callbacks.
                PooledConnectionIdleTimeout = Timeout.InfiniteTimeSpan,
                PooledConnectionLifetime = Timeout.InfiniteTimeSpan,
            };

            handler.ShouldEvictConnection = (context, _) =>
            {
                callbackConnectionIds[context.ConnectionId] = 0;
                if (callbackConnectionIds.Count >= 2)
                {
                    bothCallbacksEntered.TrySetResult();
                }

                // Block "forever". If the pool awaited the callbacks one at a time, the first connection's callback
                // would prevent the second connection's callback from ever running.
                return releaseCallbacks.Task;
            };

            using HttpClient client = new HttpClient(handler);

            try
            {
                await LoopbackServer.CreateServerAsync(async (server, uri) =>
                {
                    // Force two pooled connections: hold the first request's response open until a second request has
                    // established its own connection, so the second request can't reuse the first connection.
                    Task<string> request1 = client.GetStringAsync(uri);
                    await server.AcceptConnectionAsync(async connection1 =>
                    {
                        await connection1.ReadRequestHeaderAsync();

                        Task<string> request2 = client.GetStringAsync(uri);
                        await server.AcceptConnectionAsync(async connection2 =>
                        {
                            await connection2.ReadRequestHeaderAndSendResponseAsync(content: "2");
                        });
                        Assert.Equal("2", await request2);

                        // Complete the first request so that both connections are now idle and pooled.
                        await connection1.SendResponseAsync(content: "1");
                        Assert.Equal("1", await request1);

                        // The maintenance pass must invoke the callback for BOTH idle connections, even though the
                        // first callback it starts never completes.
                        await bothCallbacksEntered.Task.WaitAsync(TestHelper.PassingTestTimeout);
                        Assert.Equal(2, callbackConnectionIds.Count);
                    });
                });
            }
            finally
            {
                releaseCallbacks.TrySetResult(false); // Unblock the fire-and-forget callback tasks so they complete.
            }
        }

        [OuterLoop("Incurs a delay")]
        [Fact]
        public async Task ServerDisconnectsAfterInitialRequest_SubsequentRequestUsesDifferentConnection()
        {
            using (HttpClient client = CreateHttpClient())
            {
                await LoopbackServer.CreateServerAsync(async (server, uri) =>
                {
                    // Make multiple requests iteratively.
                    for (int i = 0; i < 2; i++)
                    {
                        Task<string> request = client.GetStringAsync(uri);
                        await server.AcceptConnectionSendResponseAndCloseAsync();
                        await request;

                        if (i == 0)
                        {
                            await Task.Delay(2000); // give client time to see the closing before next connect
                        }
                    }
                });
            }
        }

        [Fact]
        public async Task ServerSendsGarbageAfterInitialRequest_SubsequentRequestUsesDifferentConnection()
        {
            using (HttpClient client = CreateHttpClient())
            {
                await LoopbackServer.CreateServerAsync(async (server, uri) =>
                {
                    var releaseServer = new TaskCompletionSource();

                    // Make multiple requests iteratively.

                    Task serverTask1 = server.AcceptConnectionAsync(async connection =>
                    {
                        await connection.WriteStringAsync(LoopbackServer.GetHttpResponse(connectionClose: false) + "here is a bunch of garbage");
                        await releaseServer.Task; // keep connection alive on the server side
                    });
                    await client.GetStringAsync(uri);

                    Task serverTask2 = server.AcceptConnectionSendCustomResponseAndCloseAsync(LoopbackServer.GetHttpResponse(connectionClose: true));
                    await new[] { client.GetStringAsync(uri), serverTask2 }.WhenAllOrAnyFailed();

                    releaseServer.SetResult();
                    await serverTask1;
                });
            }
        }

        [Fact]
        public async Task ServerSendsConnectionClose_SubsequentRequestUsesDifferentConnection()
        {
            using (HttpClient client = CreateHttpClient())
            {
                await LoopbackServer.CreateServerAsync(async (server, uri) =>
                {
                    string responseBody =
                        "HTTP/1.1 200 OK\r\n" +
                        $"Date: {DateTimeOffset.UtcNow:R}\r\n" +
                        "Content-Length: 0\r\n" +
                        "Connection: close\r\n" +
                        "\r\n";

                    // Make first request.
                    Task<string> request1 = client.GetStringAsync(uri);
                    await server.AcceptConnectionAsync(async connection1 =>
                    {
                        await connection1.ReadRequestHeaderAndSendCustomResponseAsync(responseBody);
                        await request1;

                        // Make second request and expect it to be served from a different connection.
                        Task<string> request2 = client.GetStringAsync(uri);
                        await server.AcceptConnectionAsync(async connection2 =>
                        {
                            await connection2.ReadRequestHeaderAndSendCustomResponseAsync(responseBody);
                            await request2;
                        });
                    });
                });
            }
        }

        [Theory]
        [InlineData("PooledConnectionLifetime")]
        [InlineData("PooledConnectionIdleTimeout")]
        public async Task SmallConnectionTimeout_SubsequentRequestUsesDifferentConnection(string timeoutPropertyName)
        {
            using (var handler = new SocketsHttpHandler())
            {
                switch (timeoutPropertyName)
                {
                    case "PooledConnectionLifetime": handler.PooledConnectionLifetime = TimeSpan.FromMilliseconds(1); break;
                    case "PooledConnectionIdleTimeout": handler.PooledConnectionLifetime = TimeSpan.FromMilliseconds(1); break;
                    default: throw new ArgumentOutOfRangeException(nameof(timeoutPropertyName));
                }

                using (HttpClient client = CreateHttpClient(handler))
                {
                    await LoopbackServer.CreateServerAsync(async (server, uri) =>
                    {
                        // Make first request.
                        Task<string> request1 = client.GetStringAsync(uri);
                        await server.AcceptConnectionAsync(async connection =>
                        {
                            await connection.ReadRequestHeaderAndSendResponseAsync();
                            await request1;

                            // Wait a small amount of time before making the second request, to give the first request time to timeout.
                            await Task.Delay(100);

                            // Make second request and expect it to be served from a different connection.
                            Task<string> request2 = client.GetStringAsync(uri);
                            await server.AcceptConnectionAsync(async connection2 =>
                            {
                                await connection2.ReadRequestHeaderAndSendResponseAsync();
                                await request2;
                            });
                        });
                    });
                }
            }
        }

        [Theory]
        [InlineData("PooledConnectionLifetime")]
        [InlineData("PooledConnectionIdleTimeout")]
        public async Task Http2_SmallConnectionTimeout_SubsequentRequestUsesDifferentConnection(string timeoutPropertyName)
        {
            await Http2LoopbackServerFactory.CreateServerAsync(async (server, url) =>
            {
                HttpClientHandler handler = CreateHttpClientHandler(HttpVersion.Version20);
                SocketsHttpHandler s = (SocketsHttpHandler)GetUnderlyingSocketsHttpHandler(handler);
                switch (timeoutPropertyName)
                {
                    case "PooledConnectionLifetime": s.PooledConnectionLifetime = TimeSpan.FromMilliseconds(1); break;
                    case "PooledConnectionIdleTimeout": s.PooledConnectionLifetime = TimeSpan.FromMilliseconds(1); break;
                    default: throw new ArgumentOutOfRangeException(nameof(timeoutPropertyName));
                }

                using (HttpClient client = CreateHttpClient(handler))
                {
                    client.DefaultRequestVersion = HttpVersion.Version20;
                    Task<string> request1 = client.GetStringAsync(url);

                    Http2LoopbackConnection connection = await server.EstablishConnectionAsync();
                    int streamId = await connection.ReadRequestHeaderAsync();
                    await connection.SendDefaultResponseAsync(streamId);
                    await request1;

                    // Wait a small amount of time before making the second request, to give the first request time to timeout.
                    await Task.Delay(100);
                    // Grab reference to underlying socket and stream to make sure they are not disposed and closed.
                    (SocketWrapper socket, Stream stream) = connection.ResetNetwork();

                    // Make second request and expect it to be served from a different connection.
                    Task<string> request2 = client.GetStringAsync(url);
                    connection = await server.EstablishConnectionAsync();
                    streamId = await connection.ReadRequestHeaderAsync();
                    await connection.SendDefaultResponseAsync(streamId);
                    await request2;

                    // Close underlying socket from first connection.
                    await socket.CloseAsync();
                }
            });
        }

        [OuterLoop]
        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ConnectionsPooledThenDisposed_NoUnobservedTaskExceptions(bool secure)
        {
            await RemoteExecutor.Invoke(async (secureString, useVersionString) =>
            {
                var releaseServer = new TaskCompletionSource();
                await LoopbackServer.CreateClientAndServerAsync(async uri =>
                {
                    using (var handler = CreateSocketsHttpHandler(allowAllCertificates: true))
                    using (HttpClient client = CreateHttpClient(handler, useVersionString))
                    {
                        handler.PooledConnectionLifetime = TimeSpan.FromMilliseconds(1);

                        var exceptions = new List<Exception>();
                        TaskScheduler.UnobservedTaskException += (s, e) => exceptions.Add(e.Exception);

                        await client.GetStringAsync(uri);
                        await Task.Delay(10); // any value >= the lifetime
                        Task ignored = client.GetStringAsync(uri); // force the pool to look for the previous connection and find it's too old
                        await Task.Delay(100); // give some time for the connection close to fail pending reads

                        GC.Collect();
                        GC.WaitForPendingFinalizers();

                        // Note that there are race conditions here such that we may not catch every failure,
                        // and thus could have some false negatives, but there won't be any false positives.
                        Assert.True(exceptions.Count == 0, string.Concat(exceptions));

                        releaseServer.SetResult();
                    }
                }, server => server.AcceptConnectionAsync(async connection =>
                {
                    await connection.ReadRequestHeaderAndSendResponseAsync(content: "hello world");
                    await releaseServer.Task;
                }),
                new LoopbackServer.Options { UseSsl = bool.Parse(secureString) });
            }, secure.ToString(), UseVersion.ToString()).DisposeAsync();
        }

        [OuterLoop]
        [Fact]
        public void HandlerDroppedWithoutDisposal_NotKeptAlive()
        {
            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            HandlerDroppedWithoutDisposal_NotKeptAliveCore(tcs);
            for (int i = 0; i < 10; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            Assert.True(tcs.Task.IsCompleted);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void HandlerDroppedWithoutDisposal_NotKeptAliveCore(TaskCompletionSource setOnFinalized)
        {
            // This relies on knowing that in order for the connection pool to operate, it needs
            // to maintain a reference to the supplied IWebProxy.  As such, we provide a proxy
            // that when finalized will set our event, so that we can determine the state associated
            // with a handler has gone away.
            IWebProxy p = new PassthroughProxyWithFinalizerCallback(() => setOnFinalized.TrySetResult());

            // Make a bunch of requests and drop the associated HttpClient instances after making them, without disposal.
            Task.WaitAll((from i in Enumerable.Range(0, 10)
                          select LoopbackServer.CreateClientAndServerAsync(
                              url => CreateHttpClient(new SocketsHttpHandler { Proxy = p }).GetStringAsync(url),
                              server => server.AcceptConnectionSendResponseAndCloseAsync())).ToArray());
        }

        private sealed class PassthroughProxyWithFinalizerCallback : IWebProxy
        {
            private readonly Action _callback;

            public PassthroughProxyWithFinalizerCallback(Action callback) => _callback = callback;
            ~PassthroughProxyWithFinalizerCallback() => _callback();

            public ICredentials Credentials { get; set; }
            public Uri GetProxy(Uri destination) => destination;
            public bool IsBypassed(Uri host) => true;
        }

        [Fact]
        public async Task ProxyAuth_SameConnection_Succeeds()
        {
            Task serverTask = LoopbackServer.CreateServerAsync(async (proxyServer, proxyUrl) =>
            {
                string responseBody =
                        "HTTP/1.1 407 Proxy Auth Required\r\n" +
                        $"Date: {DateTimeOffset.UtcNow:R}\r\n" +
                        "Proxy-Authenticate: Basic\r\n" +
                        "Content-Length: 0\r\n" +
                        "\r\n";

                using (var handler = new HttpClientHandler())
                {
                    handler.Proxy = new UseSpecifiedUriWebProxy(proxyUrl, new NetworkCredential("abc", "password"));

                    using (HttpClient client = CreateHttpClient(handler))
                    {
                        Task<string> request = client.GetStringAsync($"http://notarealserver.com/");

                        await proxyServer.AcceptConnectionAsync(async connection =>
                        {
                            // Get first request, no body for GET.
                            await connection.ReadRequestHeaderAndSendCustomResponseAsync(responseBody).ConfigureAwait(false);
                            // Client should send another request after being rejected with 407.
                            await connection.ReadRequestHeaderAndSendResponseAsync(content: "OK").ConfigureAwait(false);
                        });

                        string response = await request;
                        Assert.Equal("OK", response);
                    }
                }
            });
            await serverTask.WaitAsync(TestHelper.PassingTestTimeout);
        }

        public static IEnumerable<object[]> IdleHttp11TlsConnection_QuietRetirement_Data() =>
            from scenario in new[]
            {
                "HandlerDispose", "IdleTimeout", "Lifetime", "ResetBeforeRetire", "RemoteCloseNotify",
                "Reuse", "ReuseThenTruncate", "ReuseThenCancel", "ReuseThenReset",
            }
            from tls13 in new[] { false, true }
            select new object[] { scenario, tls13 };

        [OuterLoop("Waits for the connection pool maintenance timer and uses RemoteExecutor.")]
        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [PlatformSpecific(TestPlatforms.Windows | TestPlatforms.Linux)]
        [MemberData(nameof(IdleHttp11TlsConnection_QuietRetirement_Data))]
        public async Task IdleHttp11TlsConnection_RetiresWithoutFirstChanceExceptionsAndPreservesBehavior(string scenario, bool tls13)
        {
            if (tls13 && !PlatformDetection.SupportsTls13)
            {
                throw new SkipTestException("TLS 1.3 is not supported.");
            }

            await RemoteExecutor.Invoke(static async (scenario, tls13String) =>
            {
                int observing = 0;
                var firstChanceExceptions = new ConcurrentQueue<Exception>();
                AppDomain.CurrentDomain.FirstChanceException += (_, e) =>
                {
                    if (Volatile.Read(ref observing) == 1)
                    {
                        firstChanceExceptions.Enqueue(e.Exception);
                    }
                };

                bool timerRetires = scenario is "IdleTimeout" or "Lifetime";
                bool reuse = scenario.StartsWith("Reuse", StringComparison.Ordinal);

                SocketsHttpHandler handler = CreateSocketsHttpHandler(allowAllCertificates: true);
                // Unless the scenario relies on the maintenance timer, keep it from scavenging or retiring the connection on its own.
                handler.PooledConnectionIdleTimeout = scenario switch
                {
                    "IdleTimeout" => TimeSpan.FromSeconds(4),
                    "Lifetime" => TimeSpan.FromSeconds(12),
                    _ => TimeSpan.FromHours(1),
                };
                handler.PooledConnectionLifetime = scenario == "Lifetime" ? TimeSpan.FromSeconds(4.5) : Timeout.InfiniteTimeSpan;
                using var client = new HttpClient(handler) { DefaultRequestVersion = HttpVersion.Version11, DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact };
                var options = new LoopbackServer.Options { UseSsl = true, SslProtocols = bool.Parse(tls13String) ? SslProtocols.Tls13 : SslProtocols.Tls12 };

                await LoopbackServer.CreateServerAsync(async (server, uri) =>
                {
                    Task<HttpResponseMessage> firstRequest = client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead);
                    // Disposed when the scenario returns, after the first-chance observation window has closed.
                    await using LoopbackServer.Connection peer = await server.EstablishConnectionAsync();
                    await peer.ReadRequestHeaderAndSendResponseAsync(content: "first");
                    IdleConnection idle;
                    using (HttpResponseMessage first = await firstRequest)
                    {
                        Stream body = await first.Content.ReadAsStreamAsync();
                        idle = new IdleConnection(body);
                        await body.CopyToAsync(Stream.Null);
                    }

                    if (!timerRetires)
                    {
                        // Start the idle read-ahead as a maintenance pass would, on the connection the pool holds.
                        idle.TakeFromPool();
                        Assert.True(idle.CheckUsabilityOnScavenge());
                        if (scenario != "ResetBeforeRetire")
                        {
                            idle.ReturnToPool();
                        }
                    }

                    // The idle read-ahead is pending, and on the idle-aware transport its socket receive is in flight.
                    idle.WaitUntilReadAheadPending();

                    if (reuse)
                    {
                        using var cts = new CancellationTokenSource();
                        Volatile.Write(ref observing, 1);
                        Task<HttpResponseMessage> secondRequest = client.GetAsync(uri, cts.Token);
                        // Reading the request on the same server connection proves the pending read-ahead was adopted.
                        await peer.ReadRequestHeaderAsync();
                        switch (scenario)
                        {
                            case "Reuse":
                                await peer.SendResponseAsync(content: "second");
                                using (HttpResponseMessage second = await secondRequest)
                                {
                                    Assert.Equal("second", await second.Content.ReadAsStringAsync());
                                }
                                Volatile.Write(ref observing, 0);
                                Assert.True(firstChanceExceptions.IsEmpty, string.Join(Environment.NewLine, firstChanceExceptions));
                                Assert.False(idle.IsSslStreamDisposed);
                                break;

                            case "ReuseThenTruncate":
                                await peer.WriteStringAsync("HTTP/1.1 200 OK\r\nContent-Length: 100\r\n\r\ntruncated");
                                await peer.DisposeAsync();
                                HttpRequestException truncated = await Assert.ThrowsAsync<HttpRequestException>(() => secondRequest);
                                Assert.Equal(HttpRequestError.ResponseEnded, truncated.HttpRequestError);
                                break;

                            case "ReuseThenCancel":
                                // The peer sends nothing, so the inherited receive stays pending until the cancellation tears it down.
                                idle.WaitUntilRequestAwaitsInheritedReceive();
                                cts.Cancel();
                                TaskCanceledException canceled = await Assert.ThrowsAnyAsync<TaskCanceledException>(() => secondRequest);
                                Assert.Equal(cts.Token, canceled.CancellationToken);
                                // The canceled request owned the adopted receive; the connection is torn down with it.
                                idle.WaitUntilConnectionClosed();
                                break;

                            case "ReuseThenReset":
                                // The response read is the adopted idle receive; a reset delivered to it must reach the caller.
                                Reset(peer);
                                HttpRequestException reset = await Assert.ThrowsAsync<HttpRequestException>(() => secondRequest);
                                Assert.Equal(SocketError.ConnectionReset, FindSocketError(reset));
                                break;
                        }

                        Volatile.Write(ref observing, 0);
                        idle.AssertIdleAwareTransportSelected();
                        return;
                    }

                    Volatile.Write(ref observing, 1);
                    SocketError resetCompletion = SocketError.Success;
                    switch (scenario)
                    {
                        case "HandlerDispose":
                            client.Dispose();
                            break;

                        case "ResetBeforeRetire":
                            resetCompletion = idle.ResetAndRetireBeforeReceiveCompletionIsProcessed(() => Reset(peer));
                            break;

                        case "RemoteCloseNotify":
                            // close_notify with TCP kept open must complete the idle read-ahead without a new request,
                            // long before the idle timeout would retire the connection.
                            await ((SslStream)peer.Stream).ShutdownAsync();
                            break;
                    }

                    if (scenario == "RemoteCloseNotify")
                    {
                        idle.WaitUntilReadAheadCompletedByPeer();
                    }
                    else
                    {
                        // The aborted read has drained and the SslStream has been disposed.
                        idle.WaitUntilRetired();
                    }

                    Volatile.Write(ref observing, 0);

                    if (scenario == "ResetBeforeRetire")
                    {
                        if (resetCompletion == SocketError.ConnectionReset)
                        {
                            // A reset delivered to the idle receive before retirement is the peer's error, not the abort caused by retirement,
                            // so it isn't reported as EOF.
                            Assert.Contains(firstChanceExceptions, e => e is IOException && FindSocketError(e) == SocketError.ConnectionReset);
                        }
                        else
                        {
                            // Where the idle zero-byte receive completes on readiness (epoll), the reset is only reported by a later receive.
                            // Retirement won the race before that receive, so the read-ahead completes as EOF without throwing.
                            Assert.Equal(SocketError.Success, resetCompletion);
                            Assert.True(firstChanceExceptions.IsEmpty, string.Join(Environment.NewLine, firstChanceExceptions));
                        }

                        idle.AssertIdleAwareTransportSelected();
                        return;
                    }

                    Assert.True(firstChanceExceptions.IsEmpty, string.Join(Environment.NewLine, firstChanceExceptions));

                    if (scenario == "RemoteCloseNotify")
                    {
                        idle.AssertIdleAwareTransportSelected();
                        Assert.Equal(0, idle.IdleReceiveBufferLength);
                    }
                    else
                    {
                        // The socket was closed, without waiting for the SslStream to be disposed.
                        Assert.Equal(0, await peer.Stream.ReadAsync(new byte[1]).AsTask().WaitAsync(TestHelper.PassingTestTimeout));
                    }

                    if (scenario != "HandlerDispose")
                    {
                        Task<string> next = client.GetStringAsync(uri);
                        await using LoopbackServer.Connection nextPeer = await server.EstablishConnectionAsync();
                        await nextPeer.ReadRequestHeaderAndSendResponseAsync(content: "next");
                        Assert.Equal("next", await next);
                        Assert.True(idle.IsSslStreamDisposed);
                    }

                    idle.AssertIdleAwareTransportSelected();
                }, options);
            }, scenario, tls13.ToString()).DisposeAsync();

            static void Reset(LoopbackServer.Connection peer)
            {
                var socket = (Socket)typeof(SocketWrapper).GetField("_socket", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(peer.Socket)!;
                socket.LingerState = new LingerOption(true, 0);
                socket.Close();
            }

            static SocketError? FindSocketError(Exception? e)
            {
                for (; e is not null; e = e.InnerException)
                {
                    if (e is SocketException se)
                    {
                        return se.SocketErrorCode;
                    }
                }

                return null;
            }
        }

        // Observes an idle HTTP/1.1 connection's read-ahead and, when it was selected, its idle-aware transport.
        // There are no public synchronization points for these transitions, so they are witnessed through private state.
        private sealed class IdleConnection
        {
            private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
            private const int ReadAheadStarted = 1;
            private const int ReadAheadCompletionReserved = 2;
            private const int ReadAheadCompleted = 3;

            private readonly object _connection;
            private readonly Type _type;
            private readonly object _idleConnections;
            private readonly SslStream _sslStream;
            private readonly object? _transport;
            private SocketAsyncEventArgs? _idleReceive;

            public IdleConnection(Stream responseBody)
            {
                _connection = responseBody.GetType().GetField("_connection", Fields)!.GetValue(responseBody)!;
                _type = _connection.GetType();
                object pool = _type.GetField("_pool", Fields)!.GetValue(_connection)!;
                _idleConnections = pool.GetType().GetField("_http11Connections", Fields)!.GetValue(pool)!;
                _sslStream = (SslStream)_type.GetField("_stream", Fields)!.GetValue(_connection)!;
                _transport = _type.GetField("_idleTransport", Fields)?.GetValue(_connection);
            }

            public bool IsSslStreamDisposed => !_sslStream.IsAuthenticated;

            public int IdleReceiveBufferLength => ((SocketAsyncEventArgs)Transport("_args")!).MemoryBuffer.Length;

            private int Status => (int)_type.GetField("_readAheadTaskStatus", Fields)!.GetValue(_connection)!;

            // Only peeked while the read-ahead is pending and unowned; once a consumer takes it, it's observed through Status instead.
            private ValueTask<int> ReadAheadTask => (ValueTask<int>)_type.GetField("_readAheadTask", Fields)!.GetValue(_connection)!;

            private object? Transport(string field) => _transport!.GetType().GetField(field, Fields)!.GetValue(_transport);

            private bool ReceiveInFlight => _transport is null || (bool)Transport("_inFlight")!;

            private bool TransportReleased => _transport is null || (!(bool)Transport("_inFlight")! && Transport("_args") is null && (bool)Transport("_disposed")!);

            public void AssertIdleAwareTransportSelected() => Assert.NotNull(_transport);

            public void TakeFromPool()
            {
                object[] args = { null };
                Assert.True((bool)_idleConnections.GetType().GetMethod("TryPop")!.Invoke(_idleConnections, args)!);
                Assert.Same(_connection, args[0]);
            }

            public void ReturnToPool() => _idleConnections.GetType().GetMethod("Push")!.Invoke(_idleConnections, new[] { _connection });

            public bool CheckUsabilityOnScavenge() => (bool)_type.GetMethod("CheckUsabilityOnScavenge")!.Invoke(_connection, null)!;

            public void WaitUntilReadAheadPending()
            {
                Assert.True(SpinWait.SpinUntil(() =>
                    // The status is published before the task is stored, so a default (completed) task means it isn't stored yet.
                    Status == ReadAheadStarted && !ReadAheadTask.IsCompleted && ReceiveInFlight,
                    TestHelper.PassingTestTimeout), "The idle read-ahead did not start.");
                _idleReceive = _transport is null ? null : (SocketAsyncEventArgs)Transport("_args")!;
            }

            // Waits until the reusing request has taken the pending read-ahead and is awaiting it, while the socket receive the idle
            // read-ahead issued is still the one in flight. Once reached, this state only changes when that receive completes.
            public void WaitUntilRequestAwaitsInheritedReceive()
            {
                AssertIdleAwareTransportSelected();
                Assert.NotNull(_idleReceive);
                FieldInfo operating = typeof(SocketAsyncEventArgs).GetField("_operating", Fields)!;
                Assert.True(SpinWait.SpinUntil(() =>
                    // SendAsync clears the stored task when it takes ownership, and only resets the status once the read completes.
                    ReadAheadTask.Equals(default(ValueTask<int>)) && Status == ReadAheadCompletionReserved,
                    TestHelper.PassingTestTimeout), "The request did not take the idle read-ahead.");
                Assert.Same(_idleReceive, Transport("_args"));
                Assert.True((bool)Transport("_inFlight")!);
                Assert.NotEqual(0, Convert.ToInt32(operating.GetValue(_idleReceive)));
                Assert.Equal(ReadAheadCompletionReserved, Status);
            }

            public void WaitUntilRetired() =>
                Assert.True(SpinWait.SpinUntil(() => Status == ReadAheadCompleted && IsSslStreamDisposed && TransportReleased, TestHelper.PassingTestTimeout),
                    "The idle connection was not retired.");

            public void WaitUntilConnectionClosed() =>
                Assert.True(SpinWait.SpinUntil(() => IsSslStreamDisposed && TransportReleased, TestHelper.PassingTestTimeout),
                    "The connection was not closed.");

            public void WaitUntilReadAheadCompletedByPeer() =>
                Assert.True(SpinWait.SpinUntil(() => Status == ReadAheadCompleted, TestHelper.PassingTestTimeout),
                    "The idle read-ahead did not observe the peer's close_notify.");

            // Holds the transport's lock so that a completed receive can't be processed until the connection has been retired.
            public SocketError ResetAndRetireBeforeReceiveCompletionIsProcessed(Action reset)
            {
                AssertIdleAwareTransportSelected();
                var gate = (Lock)Transport("_gate")!;
                var args = (SocketAsyncEventArgs)Transport("_args")!;
                FieldInfo operating = typeof(SocketAsyncEventArgs).GetField("_operating", Fields)!;

                gate.Enter();
                try
                {
                    reset();
                    // The socket operation has completed and its completion is waiting for the lock.
                    Assert.True(SpinWait.SpinUntil(() => Convert.ToInt32(operating.GetValue(args)) == 0, TestHelper.PassingTestTimeout));
                    SocketError completion = args.SocketError;
                    Assert.True(completion is SocketError.ConnectionReset || (completion is SocketError.Success && args.BytesTransferred == 0), $"Unexpected completion: {completion}");
                    Assert.True((bool)Transport("_inFlight")!);
                    ((IDisposable)_connection).Dispose();

                    // The transport is closed, but its completion can't be processed yet, so the SslStream must not have been disposed
                    // and the read-ahead must not have completed.
                    Assert.True((bool)Transport("_disposed")!);
                    Assert.True(_sslStream.IsAuthenticated);
                    Assert.Equal(ReadAheadCompletionReserved, Status);
                    return completion;
                }
                finally
                {
                    gate.Exit();
                }
            }
        }
    }

    // Exercises the SocketsHttpHandler.ShouldEvictConnection eviction context across HTTP versions. The reported
    // properties (version, endpoints, connection id) must reflect the actual connection, independent of protocol.
    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.IsNotBrowser))]
    public abstract class SocketsHttpHandler_ConnectionEviction_Test : HttpClientHandlerTestBase
    {
        public SocketsHttpHandler_ConnectionEviction_Test(ITestOutputHelper output) : base(output) { }

        // Serves a single request and holds the connection open (idle and pooled on the client) until releaseSignal
        // completes, so the pool's maintenance pass can evaluate it for eviction. Keep-alive handling is protocol
        // specific, so each version supplies its own implementation.
        protected abstract Task ServeRequestAndHoldConnectionAsync(GenericLoopbackServer server, Task releaseSignal);

        // Serves two sequential requests on a single, reused connection. If the client were to open a second
        // connection (for example because the first was evicted), the single-connection server loop would never see
        // the second request and the test would time out. Reuse semantics are protocol specific, so each version
        // supplies its own implementation.
        protected abstract Task ServeTwoRequestsOnSameConnectionAsync(GenericLoopbackServer server);

        // Serves one request on a first connection, waits until the eviction callback has retired that connection
        // (firstConnectionEvicted), then serves a second request on a brand new connection. Tearing down the retired
        // connection without disrupting the fresh accept is protocol specific, so each version supplies its own
        // implementation.
        protected abstract Task ServeRequestThenReplaceOnNewConnectionAsync(GenericLoopbackServer server, Task firstConnectionEvicted);

        [OuterLoop("Waits for the connection pool maintenance timer to fire.")]
        [Fact]
        public async Task ShouldEvictConnection_Context_ReportsRequestVersionAndEndpoint()
        {
            var evictionObserved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            SocketsHttpConnectionEvictionContext capturedContext = null;

            using HttpClientHandler handler = CreateHttpClientHandler();
            SocketsHttpHandler socketsHandler = GetUnderlyingSocketsHttpHandler(handler);
            socketsHandler.PooledConnectionLifetime = Timeout.InfiniteTimeSpan;
            socketsHandler.PooledConnectionIdleTimeout = TimeSpan.FromSeconds(4);
            socketsHandler.ShouldEvictConnection = (context, _) =>
            {
                // Capture the context here (exceptions thrown from this callback are swallowed by the pool, so we
                // assert on the client side instead).
                capturedContext ??= context;
                evictionObserved.TrySetResult();
                return Task.FromResult(false); // Never evict; we only observe the context.
            };

            using HttpClient client = CreateHttpClient(handler);

            await LoopbackServerFactory.CreateClientAndServerAsync(
                async uri =>
                {
                    using HttpRequestMessage request = CreateRequest(HttpMethod.Get, uri, UseVersion, exactVersion: true);
                    using (HttpResponseMessage response = await client.SendAsync(TestAsync, request))
                    {
                        Assert.True(response.IsSuccessStatusCode);
                    }

                    // The idle connection is evaluated by the pool maintenance pass.
                    await evictionObserved.Task.WaitAsync(TestHelper.PassingTestTimeout);

                    Assert.NotNull(capturedContext);
                    // The context reports the version the request actually used and the endpoint it targeted.
                    Assert.Equal(UseVersion, capturedContext.HttpVersion);
                    Assert.Equal(uri.IdnHost, capturedContext.DnsEndPoint.Host);
                    Assert.Equal(uri.Port, capturedContext.DnsEndPoint.Port);
                    Assert.NotNull(capturedContext.RemoteEndPoint);
                    // The id stamped on the request matches the eviction context's id: both refer to the same connection.
                    Assert.Equal(request.ConnectionId, capturedContext.ConnectionId);
                },
                server => ServeRequestAndHoldConnectionAsync(server, evictionObserved.Task),
                options: new GenericLoopbackOptions());
        }

        [OuterLoop("Waits for the connection pool maintenance timer to fire.")]
        [Fact]
        public async Task ConnectTunnel_EndToEnd_ConnectionIdFlowsThroughCallbacksAndEviction()
        {
            if (UseVersion == HttpVersion.Version30)
            {
                return; // HTTP/3 (QUIC) cannot be tunneled through an HTTP CONNECT proxy.
            }

            if (!PlatformDetection.IsTlsSupported)
            {
                return;
            }

            if (UseVersion == HttpVersion.Version20 && !PlatformDetection.SupportsAlpn)
            {
                return; // HTTP/2 over TLS requires ALPN to negotiate.
            }

            var evictionObserved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            SocketsHttpConnectionEvictionContext capturedContext = null;

            // A CONNECT tunnel uses two connections: the transport to the proxy (the "tunnel", always HTTP/1.1 for the
            // CONNECT) and a distinct connection layered over it that actually serves the request (the "inner"
            // connection, e.g. HTTP/2). Capture each callback's connection id to verify how they flow end to end.
            long connectCallbackId = -1;
            var plaintextInvocations = new List<(Version Version, long ConnectionId)>();
            long? requestConnectionId = null;

            using LoopbackProxyServer proxyServer = LoopbackProxyServer.Create();

            using HttpClientHandler handler = CreateHttpClientHandler();
            SocketsHttpHandler socketsHandler = GetUnderlyingSocketsHttpHandler(handler);
            socketsHandler.PooledConnectionLifetime = Timeout.InfiniteTimeSpan;
            socketsHandler.PooledConnectionIdleTimeout = TimeSpan.FromSeconds(4);
            handler.Proxy = new WebProxy(proxyServer.Uri);
            socketsHandler.ConnectCallback = async (context, ct) =>
            {
                // The only transport a ConnectCallback establishes here is the tunnel to the proxy.
                if (connectCallbackId == -1)
                {
                    connectCallbackId = context.ConnectionId;
                }
                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                await socket.ConnectAsync(context.DnsEndPoint, ct);
                return new NetworkStream(socket, ownsSocket: true);
            };
            socketsHandler.PlaintextStreamFilter = (context, _) =>
            {
                lock (plaintextInvocations)
                {
                    plaintextInvocations.Add((context.NegotiatedHttpVersion, context.ConnectionId));
                }
                return ValueTask.FromResult(context.PlaintextStream);
            };
            socketsHandler.ShouldEvictConnection = (context, _) =>
            {
                capturedContext ??= context;
                evictionObserved.TrySetResult();
                return Task.FromResult(false);
            };

            using HttpClient client = CreateHttpClient(handler);

            await LoopbackServerFactory.CreateClientAndServerAsync(
                async uri =>
                {
                    using (HttpRequestMessage request = CreateRequest(HttpMethod.Get, uri, UseVersion, exactVersion: true))
                    using (HttpResponseMessage response = await client.SendAsync(TestAsync, request))
                    {
                        Assert.True(response.IsSuccessStatusCode);
                        requestConnectionId = request.ConnectionId;
                    }

                    await evictionObserved.Task.WaitAsync(TestHelper.PassingTestTimeout);

                    // The ConnectCallback saw the tunnel's transport connection to the proxy.
                    Assert.NotEqual(-1, connectCallbackId);

                    // The plaintext filter runs once per hop: first on the HTTP/1.1 CONNECT connection (the tunnel), then
                    // on the connection negotiated with the origin over it (the inner connection, at the request version).
                    Assert.Equal(2, plaintextInvocations.Count);
                    Assert.Equal(HttpVersion.Version11, plaintextInvocations[0].Version);
                    Assert.Equal(UseVersion, plaintextInvocations[1].Version);

                    // The first filter hop and the ConnectCallback observe the same (tunnel) connection id...
                    Assert.Equal(connectCallbackId, plaintextInvocations[0].ConnectionId);
                    // ...while the second filter hop, the request, and the eviction context all observe the distinct
                    // inner connection id that actually served the request.
                    Assert.NotNull(requestConnectionId);
                    Assert.Equal(requestConnectionId.Value, plaintextInvocations[1].ConnectionId);
                    Assert.NotEqual(connectCallbackId, requestConnectionId.Value);

                    Assert.NotNull(capturedContext);
                    Assert.Equal(requestConnectionId.Value, capturedContext.ConnectionId);
                    // The CONNECT tunnel to the proxy is always HTTP/1, but the reported version is the end-to-end
                    // request version, and the DnsEndPoint is the tunneled origin (not the proxy).
                    Assert.Equal(UseVersion, capturedContext.HttpVersion);
                    Assert.Equal(uri.IdnHost, capturedContext.DnsEndPoint.Host);
                    Assert.Equal(uri.Port, capturedContext.DnsEndPoint.Port);
                },
                server => ServeRequestAndHoldConnectionAsync(server, evictionObserved.Task),
                // HTTPS origin forces the proxy hop to be an HTTP/1 CONNECT tunnel regardless of the request version.
                options: new GenericLoopbackOptions { UseSsl = true });
        }

        [OuterLoop("Waits for the connection pool maintenance timer to fire.")]
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ShouldEvictConnection_CallbackReturnsTrue_ConnectionEvictedAndReplaced(bool useAsyncCallback)
        {
            var firstConnectionEvicted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var firstConnectionDisposalTokenCanceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            SocketsHttpConnectionEvictionContext capturedContext = null;

            using HttpClientHandler handler = CreateHttpClientHandler();
            SocketsHttpHandler socketsHandler = GetUnderlyingSocketsHttpHandler(handler);
            // A 4s idle timeout drives the pool maintenance timer (which invokes the eviction callback) to fire
            // roughly once a second. Lifetime is disabled so a connection isn't retired for age during the test.
            socketsHandler.PooledConnectionIdleTimeout = TimeSpan.FromSeconds(4);
            socketsHandler.PooledConnectionLifetime = Timeout.InfiniteTimeSpan;
            socketsHandler.ShouldEvictConnection = async (context, cancellationToken) =>
            {
                // Only one connection is evaluated at a time in this test, so no synchronization is needed here.
                if (useAsyncCallback)
                {
                    await Task.Delay(10); // Exercise the path where the callback completes asynchronously.
                }

                capturedContext ??= context;
                if (context.ConnectionId == capturedContext.ConnectionId)
                {
                    // The token is canceled when the connection is disposed (i.e. once it has been retired).
                    cancellationToken.Register(static s => ((TaskCompletionSource)s).TrySetResult(), firstConnectionDisposalTokenCanceled);
                    firstConnectionEvicted.TrySetResult();
                    return true; // Evict only the first connection we observe.
                }

                return false;
            };

            using HttpClient client = CreateHttpClient(handler);

            await LoopbackServerFactory.CreateClientAndServerAsync(
                async uri =>
                {
                    using (HttpRequestMessage request = CreateRequest(HttpMethod.Get, uri, UseVersion, exactVersion: true))
                    using (HttpResponseMessage response = await client.SendAsync(TestAsync, request))
                    {
                        Assert.True(response.IsSuccessStatusCode);
                    }

                    // Wait for the maintenance timer to invoke the eviction callback for the first connection, then for
                    // the pool to actually retire it (its disposal cancels the token passed to the eviction callback).
                    await firstConnectionEvicted.Task.WaitAsync(TestHelper.PassingTestTimeout);
                    await firstConnectionDisposalTokenCanceled.Task.WaitAsync(TestHelper.PassingTestTimeout);

                    // The next request must land on a brand new connection, because the first was evicted.
                    using (HttpRequestMessage request = CreateRequest(HttpMethod.Get, uri, UseVersion, exactVersion: true))
                    using (HttpResponseMessage response = await client.SendAsync(TestAsync, request))
                    {
                        Assert.True(response.IsSuccessStatusCode);
                    }

                    Assert.NotNull(capturedContext);
                    Assert.Equal(UseVersion, capturedContext.HttpVersion);
                    Assert.NotNull(capturedContext.RemoteEndPoint);
                    Assert.Equal(uri.IdnHost, capturedContext.DnsEndPoint.Host);
                    Assert.Equal(uri.Port, capturedContext.DnsEndPoint.Port);
                },
                server => ServeRequestThenReplaceOnNewConnectionAsync(server, firstConnectionEvicted.Task),
                options: new GenericLoopbackOptions());
        }

        [OuterLoop("Waits for the connection pool maintenance timer to fire.")]
        [Theory]
        [InlineData(false)] // The callback returns false.
        [InlineData(true)]  // The callback throws.
        public async Task ShouldEvictConnection_CallbackDoesNotEvict_ConnectionReused(bool callbackThrows)
        {
            var callbackInvoked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            using HttpClientHandler handler = CreateHttpClientHandler();
            SocketsHttpHandler socketsHandler = GetUnderlyingSocketsHttpHandler(handler);
            // Use an infinite idle timeout so a slow/busy machine can't scavenge the connection for idleness in the
            // window between the two requests. The eviction callback still runs promptly on the maintenance timer's
            // minimum cadence (see ShouldEvictConnection_InfiniteIdleTimeout_CallbackInvokedOnMinimumCadence).
            socketsHandler.PooledConnectionIdleTimeout = Timeout.InfiniteTimeSpan;
            socketsHandler.PooledConnectionLifetime = Timeout.InfiniteTimeSpan;
            socketsHandler.ShouldEvictConnection = (context, _) =>
            {
                callbackInvoked.TrySetResult();

                // A throwing callback is treated the same as one that declined to evict: the exception is
                // swallowed and the connection is left in the pool. This is an implementation choice, not a guarantee.
                if (callbackThrows)
                {
                    throw new InvalidOperationException("Eviction callback failure should not affect the pool.");
                }

                return Task.FromResult(false);
            };

            using HttpClient client = CreateHttpClient(handler);

            await LoopbackServerFactory.CreateClientAndServerAsync(
                async uri =>
                {
                    long firstConnectionId;
                    using (HttpRequestMessage request1 = CreateRequest(HttpMethod.Get, uri, UseVersion, exactVersion: true))
                    using (HttpResponseMessage response1 = await client.SendAsync(TestAsync, request1))
                    {
                        Assert.True(response1.IsSuccessStatusCode);
                        Assert.NotNull(request1.ConnectionId);
                        firstConnectionId = request1.ConnectionId.Value;
                    }

                    // Wait until the callback has been invoked at least once, proving the maintenance timer ran.
                    await callbackInvoked.Task.WaitAsync(TestHelper.PassingTestTimeout);

                    // Because nothing was evicted, the second request must be served on the same connection.
                    using (HttpRequestMessage request2 = CreateRequest(HttpMethod.Get, uri, UseVersion, exactVersion: true))
                    using (HttpResponseMessage response2 = await client.SendAsync(TestAsync, request2))
                    {
                        Assert.True(response2.IsSuccessStatusCode);
                        Assert.Equal(firstConnectionId, request2.ConnectionId);
                    }
                },
                server => ServeTwoRequestsOnSameConnectionAsync(server),
                options: new GenericLoopbackOptions());
        }

        [OuterLoop("Waits for the connection pool maintenance timer to fire.")]
        [Fact]
        public async Task ShouldEvictConnection_InfiniteIdleTimeout_CallbackInvokedOnMinimumCadence()
        {
            var callbackInvoked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            using HttpClientHandler handler = CreateHttpClientHandler();
            SocketsHttpHandler socketsHandler = GetUnderlyingSocketsHttpHandler(handler);
            // With both timeouts infinite, the maintenance timer would otherwise run only on its 30s default.
            // Setting the eviction callback must shorten the timer period so the callback still runs promptly.
            socketsHandler.PooledConnectionIdleTimeout = Timeout.InfiniteTimeSpan;
            socketsHandler.PooledConnectionLifetime = Timeout.InfiniteTimeSpan;
            socketsHandler.ShouldEvictConnection = (context, _) =>
            {
                callbackInvoked.TrySetResult();
                return Task.FromResult(false); // Don't evict; we only care that the callback runs.
            };

            using HttpClient client = CreateHttpClient(handler);

            await LoopbackServerFactory.CreateClientAndServerAsync(
                async uri =>
                {
                    using (HttpRequestMessage request = CreateRequest(HttpMethod.Get, uri, UseVersion, exactVersion: true))
                    using (HttpResponseMessage response = await client.SendAsync(TestAsync, request))
                    {
                        Assert.True(response.IsSuccessStatusCode);
                    }

                    // The connection is now pooled. The callback must be invoked well before the 30s default that
                    // an infinite idle timeout would otherwise impose.
                    await callbackInvoked.Task.WaitAsync(TimeSpan.FromSeconds(20));
                },
                server => ServeRequestAndHoldConnectionAsync(server, callbackInvoked.Task),
                options: new GenericLoopbackOptions());
        }

        [Fact]
        public async Task ConnectionId_SetOnRequest_MatchesConnectCallbackId()
        {
            if (UseVersion == HttpVersion.Version30)
            {
                return; // ConnectCallback is not invoked for HTTP/3 (QUIC), so there is no connect-time id to correlate.
            }

            long connectCallbackId = -1;

            using HttpClientHandler handler = CreateHttpClientHandler();
            SocketsHttpHandler socketsHandler = GetUnderlyingSocketsHttpHandler(handler);
            socketsHandler.ConnectCallback = async (context, ct) =>
            {
                connectCallbackId = context.ConnectionId;
                return await DefaultConnectCallback(context.DnsEndPoint, ct);
            };

            using HttpClient client = CreateHttpClient(handler);

            await LoopbackServerFactory.CreateClientAndServerAsync(
                async uri =>
                {
                    using HttpRequestMessage request = CreateRequest(HttpMethod.Get, uri, UseVersion, exactVersion: true);
                    Assert.Null(request.ConnectionId);

                    using (HttpResponseMessage response = await client.SendAsync(TestAsync, request))
                    {
                        Assert.True(response.IsSuccessStatusCode);
                    }

                    // The id observed by the ConnectCallback is exactly the one stamped on the request that used the connection.
                    Assert.NotEqual(-1, connectCallbackId);
                    Assert.NotNull(request.ConnectionId);
                    Assert.Equal(connectCallbackId, request.ConnectionId.Value);
                },
                server => server.HandleRequestAsync(content: "hello"),
                options: new GenericLoopbackOptions());
        }
    }

    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.IsNotBrowser))]
    public sealed class SocketsHttpHandler_ConnectionEviction_Test_Http1 : SocketsHttpHandler_ConnectionEviction_Test
    {
        public SocketsHttpHandler_ConnectionEviction_Test_Http1(ITestOutputHelper output) : base(output) { }
        protected override Version UseVersion => HttpVersion.Version11;

        protected override Task ServeRequestAndHoldConnectionAsync(GenericLoopbackServer server, Task releaseSignal) =>
            ((LoopbackServer)server).AcceptConnectionAsync(async connection =>
            {
                await connection.ReadRequestHeaderAndSendResponseAsync(content: "hello");
                await releaseSignal;
            });

        protected override Task ServeTwoRequestsOnSameConnectionAsync(GenericLoopbackServer server) =>
            ((LoopbackServer)server).AcceptConnectionAsync(async connection =>
            {
                await connection.ReadRequestHeaderAndSendResponseAsync(content: "hello");
                await connection.ReadRequestHeaderAndSendResponseAsync(content: "hello");
            });

        protected override async Task ServeRequestThenReplaceOnNewConnectionAsync(GenericLoopbackServer server, Task firstConnectionEvicted)
        {
            LoopbackServer loopbackServer = (LoopbackServer)server;
            await loopbackServer.AcceptConnectionAsync(async connection =>
            {
                await connection.ReadRequestHeaderAndSendResponseAsync(content: "hello");
                // Returns null (EOF) once the evicted connection is disposed by the pool.
                await connection.ReadLineAsync();
            });
            await loopbackServer.AcceptConnectionAsync(async connection =>
            {
                await connection.ReadRequestHeaderAndSendResponseAsync(content: "hello");
            });
        }
    }

    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.IsNotBrowser))]
    public sealed class SocketsHttpHandler_ConnectionEviction_Test_Http2 : SocketsHttpHandler_ConnectionEviction_Test
    {
        public SocketsHttpHandler_ConnectionEviction_Test_Http2(ITestOutputHelper output) : base(output) { }
        protected override Version UseVersion => HttpVersion.Version20;

        protected override async Task ServeRequestAndHoldConnectionAsync(GenericLoopbackServer server, Task releaseSignal)
        {
            await using Http2LoopbackConnection connection = await ((Http2LoopbackServer)server).EstablishConnectionAsync();
            int streamId = await connection.ReadRequestHeaderAsync();
            await connection.SendDefaultResponseAsync(streamId);
            await releaseSignal;
        }

        protected override async Task ServeTwoRequestsOnSameConnectionAsync(GenericLoopbackServer server)
        {
            await using Http2LoopbackConnection connection = await ((Http2LoopbackServer)server).EstablishConnectionAsync();
            int streamId = await connection.ReadRequestHeaderAsync();
            await connection.SendDefaultResponseAsync(streamId);
            streamId = await connection.ReadRequestHeaderAsync();
            await connection.SendDefaultResponseAsync(streamId);
        }

        protected override async Task ServeRequestThenReplaceOnNewConnectionAsync(GenericLoopbackServer server, Task firstConnectionEvicted)
        {
            Http2LoopbackServer http2Server = (Http2LoopbackServer)server;

            Http2LoopbackConnection connection = await http2Server.EstablishConnectionAsync();
            int streamId = await connection.ReadRequestHeaderAsync();
            await connection.SendDefaultResponseAsync(streamId);

            await firstConnectionEvicted.WaitAsync(TestHelper.PassingTestTimeout);

            // Detach the evicted connection's socket so its eviction-triggered teardown doesn't interfere with
            // establishing the replacement connection.
            (SocketWrapper socket, _) = connection.ResetNetwork();

            connection = await http2Server.EstablishConnectionAsync();
            streamId = await connection.ReadRequestHeaderAsync();
            await connection.SendDefaultResponseAsync(streamId);

            await socket.CloseAsync();
        }
    }

    [ConditionalClass(typeof(HttpClientHandlerTestBase), nameof(IsHttp3Supported))]
    public sealed class SocketsHttpHandler_ConnectionEviction_Test_Http3 : SocketsHttpHandler_ConnectionEviction_Test
    {
        public SocketsHttpHandler_ConnectionEviction_Test_Http3(ITestOutputHelper output) : base(output) { }
        protected override Version UseVersion => HttpVersion.Version30;

        protected override async Task ServeRequestAndHoldConnectionAsync(GenericLoopbackServer server, Task releaseSignal)
        {
            await using GenericLoopbackConnection connection = await server.EstablishGenericConnectionAsync();
            Http3LoopbackStream stream = await ((Http3LoopbackConnection)connection).AcceptRequestStreamAsync();
            await stream.HandleRequestAsync();
            await releaseSignal;
        }

        protected override async Task ServeTwoRequestsOnSameConnectionAsync(GenericLoopbackServer server)
        {
            await using GenericLoopbackConnection connection = await server.EstablishGenericConnectionAsync();
            var http3Connection = (Http3LoopbackConnection)connection;
            Http3LoopbackStream stream = await http3Connection.AcceptRequestStreamAsync();
            await stream.HandleRequestAsync();
            stream = await http3Connection.AcceptRequestStreamAsync();
            await stream.HandleRequestAsync();
        }

        protected override async Task ServeRequestThenReplaceOnNewConnectionAsync(GenericLoopbackServer server, Task firstConnectionEvicted)
        {
            await using (GenericLoopbackConnection connection = await server.EstablishGenericConnectionAsync())
            {
                Http3LoopbackStream stream = await ((Http3LoopbackConnection)connection).AcceptRequestStreamAsync();
                await stream.HandleRequestAsync();
                await firstConnectionEvicted.WaitAsync(TestHelper.PassingTestTimeout);
            }

            await using (GenericLoopbackConnection connection = await server.EstablishGenericConnectionAsync())
            {
                Http3LoopbackStream stream = await ((Http3LoopbackConnection)connection).AcceptRequestStreamAsync();
                await stream.HandleRequestAsync();
            }
        }
    }

    // System.Net.Sockets is not supported on this platform
    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.IsNotBrowser))]
    public sealed class SocketsHttpHandler_PublicAPIBehavior_Test
    {
        [Fact]
        public void AllowAutoRedirect_GetSet_Roundtrips()
        {
            using (var handler = new SocketsHttpHandler())
            {
                Assert.True(handler.AllowAutoRedirect);

                handler.AllowAutoRedirect = true;
                Assert.True(handler.AllowAutoRedirect);

                handler.AllowAutoRedirect = false;
                Assert.False(handler.AllowAutoRedirect);
            }
        }

        [Fact]
        public void AutomaticDecompression_GetSet_Roundtrips()
        {
            using (var handler = new SocketsHttpHandler())
            {
                Assert.Equal(DecompressionMethods.None, handler.AutomaticDecompression);

                handler.AutomaticDecompression = DecompressionMethods.GZip;
                Assert.Equal(DecompressionMethods.GZip, handler.AutomaticDecompression);

                handler.AutomaticDecompression = DecompressionMethods.Deflate;
                Assert.Equal(DecompressionMethods.Deflate, handler.AutomaticDecompression);

                handler.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                Assert.Equal(DecompressionMethods.GZip | DecompressionMethods.Deflate, handler.AutomaticDecompression);
            }
        }

        [Fact]
        public void CookieContainer_GetSet_Roundtrips()
        {
            using (var handler = new SocketsHttpHandler())
            {
                CookieContainer container = handler.CookieContainer;
                Assert.Same(container, handler.CookieContainer);

                var newContainer = new CookieContainer();
                handler.CookieContainer = newContainer;
                Assert.Same(newContainer, handler.CookieContainer);
            }
        }

        [Fact]
        public void Credentials_GetSet_Roundtrips()
        {
            using (var handler = new SocketsHttpHandler())
            {
                Assert.Null(handler.Credentials);

                var newCredentials = new NetworkCredential("username", "password");
                handler.Credentials = newCredentials;
                Assert.Same(newCredentials, handler.Credentials);
            }
        }

        [Fact]
        public void DefaultProxyCredentials_GetSet_Roundtrips()
        {
            using (var handler = new SocketsHttpHandler())
            {
                Assert.Null(handler.DefaultProxyCredentials);

                var newCredentials = new NetworkCredential("username", "password");
                handler.DefaultProxyCredentials = newCredentials;
                Assert.Same(newCredentials, handler.DefaultProxyCredentials);
            }
        }

        [Fact]
        public void KeepAlivePing_GetSet_Roundtrips()
        {
            using var handler = new SocketsHttpHandler();

            var testTimeSpanValue = TimeSpan.FromSeconds(5);
            var invalidTimeSpanValue = TimeSpan.FromTicks(TimeSpan.TicksPerSecond - 1);

            Assert.Equal(TimeSpan.FromSeconds(20), handler.KeepAlivePingTimeout);
            handler.KeepAlivePingTimeout = testTimeSpanValue;
            Assert.Equal(testTimeSpanValue, handler.KeepAlivePingTimeout);

            Assert.Equal(Timeout.InfiniteTimeSpan, handler.KeepAlivePingDelay);
            handler.KeepAlivePingDelay = testTimeSpanValue;
            Assert.Equal(testTimeSpanValue, handler.KeepAlivePingDelay);

            Assert.Equal(HttpKeepAlivePingPolicy.Always, handler.KeepAlivePingPolicy);
            handler.KeepAlivePingPolicy = HttpKeepAlivePingPolicy.WithActiveRequests;
            Assert.Equal(HttpKeepAlivePingPolicy.WithActiveRequests, handler.KeepAlivePingPolicy);

            Assert.Throws<ArgumentOutOfRangeException>(() => handler.KeepAlivePingTimeout = invalidTimeSpanValue);
            Assert.Throws<ArgumentOutOfRangeException>(() => handler.KeepAlivePingDelay = invalidTimeSpanValue);
        }

        [Fact]
        public void MaxAutomaticRedirections_GetSet_Roundtrips()
        {
            using (var handler = new SocketsHttpHandler())
            {
                Assert.Equal(50, handler.MaxAutomaticRedirections);

                handler.MaxAutomaticRedirections = int.MaxValue;
                Assert.Equal(int.MaxValue, handler.MaxAutomaticRedirections);

                handler.MaxAutomaticRedirections = 1;
                Assert.Equal(1, handler.MaxAutomaticRedirections);

                AssertExtensions.Throws<ArgumentOutOfRangeException>("value", () => handler.MaxAutomaticRedirections = 0);
                AssertExtensions.Throws<ArgumentOutOfRangeException>("value", () => handler.MaxAutomaticRedirections = -1);
            }
        }

        [Fact]
        public void MaxConnectionsPerServer_GetSet_Roundtrips()
        {
            using (var handler = new SocketsHttpHandler())
            {
                Assert.Equal(int.MaxValue, handler.MaxConnectionsPerServer);

                handler.MaxConnectionsPerServer = int.MaxValue;
                Assert.Equal(int.MaxValue, handler.MaxConnectionsPerServer);

                handler.MaxConnectionsPerServer = 1;
                Assert.Equal(1, handler.MaxConnectionsPerServer);

                AssertExtensions.Throws<ArgumentOutOfRangeException>("value", () => handler.MaxConnectionsPerServer = 0);
                AssertExtensions.Throws<ArgumentOutOfRangeException>("value", () => handler.MaxConnectionsPerServer = -1);
            }
        }

        [Fact]
        public void MaxResponseHeadersLength_GetSet_Roundtrips()
        {
            using (var handler = new SocketsHttpHandler())
            {
                Assert.Equal(64, handler.MaxResponseHeadersLength);

                handler.MaxResponseHeadersLength = int.MaxValue;
                Assert.Equal(int.MaxValue, handler.MaxResponseHeadersLength);

                handler.MaxResponseHeadersLength = 1;
                Assert.Equal(1, handler.MaxResponseHeadersLength);

                AssertExtensions.Throws<ArgumentOutOfRangeException>("value", () => handler.MaxResponseHeadersLength = 0);
                AssertExtensions.Throws<ArgumentOutOfRangeException>("value", () => handler.MaxResponseHeadersLength = -1);
            }
        }

        [Fact]
        public void PreAuthenticate_GetSet_Roundtrips()
        {
            using (var handler = new SocketsHttpHandler())
            {
                Assert.False(handler.PreAuthenticate);

                handler.PreAuthenticate = false;
                Assert.False(handler.PreAuthenticate);

                handler.PreAuthenticate = true;
                Assert.True(handler.PreAuthenticate);
            }
        }

        [Fact]
        public void PooledConnectionIdleTimeout_GetSet_Roundtrips()
        {
            using (var handler = new SocketsHttpHandler())
            {
                Assert.Equal(TimeSpan.FromMinutes(1), handler.PooledConnectionIdleTimeout);

                handler.PooledConnectionIdleTimeout = Timeout.InfiniteTimeSpan;
                Assert.Equal(Timeout.InfiniteTimeSpan, handler.PooledConnectionIdleTimeout);

                handler.PooledConnectionIdleTimeout = TimeSpan.FromSeconds(0);
                Assert.Equal(TimeSpan.FromSeconds(0), handler.PooledConnectionIdleTimeout);

                handler.PooledConnectionIdleTimeout = TimeSpan.FromSeconds(1);
                Assert.Equal(TimeSpan.FromSeconds(1), handler.PooledConnectionIdleTimeout);

                AssertExtensions.Throws<ArgumentOutOfRangeException>("value", () => handler.PooledConnectionIdleTimeout = TimeSpan.FromSeconds(-2));
            }
        }

        [Fact]
        public void PooledConnectionLifetime_GetSet_Roundtrips()
        {
            using (var handler = new SocketsHttpHandler())
            {
                Assert.Equal(Timeout.InfiniteTimeSpan, handler.PooledConnectionLifetime);

                handler.PooledConnectionLifetime = Timeout.InfiniteTimeSpan;
                Assert.Equal(Timeout.InfiniteTimeSpan, handler.PooledConnectionLifetime);

                handler.PooledConnectionLifetime = TimeSpan.FromSeconds(0);
                Assert.Equal(TimeSpan.FromSeconds(0), handler.PooledConnectionLifetime);

                handler.PooledConnectionLifetime = TimeSpan.FromSeconds(1);
                Assert.Equal(TimeSpan.FromSeconds(1), handler.PooledConnectionLifetime);

                AssertExtensions.Throws<ArgumentOutOfRangeException>("value", () => handler.PooledConnectionLifetime = TimeSpan.FromSeconds(-2));
            }
        }

        [Fact]
        public void ShouldEvictConnection_GetSet_Roundtrips()
        {
            using (var handler = new SocketsHttpHandler())
            {
                Assert.Null(handler.ShouldEvictConnection);

                Func<SocketsHttpConnectionEvictionContext, CancellationToken, Task<bool>> callback = static (_, _) => Task.FromResult(false);
                handler.ShouldEvictConnection = callback;
                Assert.Same(callback, handler.ShouldEvictConnection);

                handler.ShouldEvictConnection = null;
                Assert.Null(handler.ShouldEvictConnection);
            }
        }

        [Fact]
        public async Task ConnectionId_StampedOnRequest_EvenWhenSendFails()
        {
            long connectCallbackId = -1;

            using var handler = new SocketsHttpHandler();
            handler.ConnectCallback = async (context, ct) =>
            {
                connectCallbackId = context.ConnectionId;
                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                await socket.ConnectAsync(context.DnsEndPoint, ct);
                return new NetworkStream(socket, ownsSocket: true);
            };

            using HttpClient client = new HttpClient(handler);

            await LoopbackServer.CreateClientAndServerAsync(
                async uri =>
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, uri);

                    Assert.Null(request.ConnectionId);

                    await Assert.ThrowsAsync<HttpRequestException>(() => client.SendAsync(request));

                    // The connection id is stamped on the request even though the send failed.
                    Assert.NotNull(request.ConnectionId);
                    Assert.Equal(connectCallbackId, request.ConnectionId.Value);
                },
                async server =>
                {
                    await server.AcceptConnectionAsync(async connection =>
                    {
                        await connection.ReadRequestHeaderAsync();
                        // A malformed status line makes the client throw a (non-retryable) HttpRequestException.
                        await connection.SendResponseAsync("INVALID RESPONSE LINE\r\n\r\n");
                    });
                });
        }

        [Fact]
        public async Task ConnectionId_GracefulRetryTimesOutWhileConnecting_ConnectionIdCleared()
        {
            var retryConnecting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int connectAttempts = 0;
            using var cts = new CancellationTokenSource();

            using var handler = new SocketsHttpHandler();
            handler.ConnectCallback = async (context, ct) =>
            {
                if (Interlocked.Increment(ref connectAttempts) == 1)
                {
                    var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                    await socket.ConnectAsync(context.DnsEndPoint, ct);
                    return new NetworkStream(socket, ownsSocket: true);
                }

                // The retry's connection never completes: signal the test and block until the request is canceled.
                retryConnecting.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
                throw new UnreachableException();
            };

            using HttpClient client = new HttpClient(handler);

            await LoopbackServer.CreateClientAndServerAsync(
                async uri =>
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                    Task<HttpResponseMessage> requestTask = client.SendAsync(request, cts.Token);

                    // Wait until the request is stuck establishing the next connection, then cancel it.
                    await retryConnecting.Task;
                    cts.Cancel();

                    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => requestTask);

                    // The first connection was abandoned by the graceful retry and the retry never produced a
                    // connection, so the request must not still point at the first connection.
                    Assert.Null(request.ConnectionId);
                },
                async server =>
                {
                    // First attempt: read the request, then close the connection so the request is gracefully retried.
                    await server.AcceptConnectionAsync(async connection =>
                    {
                        await connection.ReadRequestHeaderAsync();
                    });
                });
        }

        [Fact]
        public async Task ConnectionId_ForwardingProxy_MatchesConnectCallbackId()
        {
            using LoopbackProxyServer proxyServer = LoopbackProxyServer.Create();

            long connectCallbackId = -1;

            using var handler = new SocketsHttpHandler
            {
                Proxy = new WebProxy(proxyServer.Uri),
            };
            handler.ConnectCallback = async (context, ct) =>
            {
                // A plain (forwarding) proxy uses a single connection that targets the proxy itself and also serves
                // the request, so the id observed here is the one that ends up on the request.
                connectCallbackId = context.ConnectionId;
                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                await socket.ConnectAsync(context.DnsEndPoint, ct);
                return new NetworkStream(socket, ownsSocket: true);
            };

            using HttpClient client = new HttpClient(handler);

            await LoopbackServer.CreateServerAsync(async (server, uri) =>
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                Assert.Null(request.ConnectionId);

                Task<HttpResponseMessage> requestTask = client.SendAsync(request);
                await server.AcceptConnectionAsync(async connection =>
                {
                    await connection.ReadRequestHeaderAndSendResponseAsync(content: "hello");
                });
                using HttpResponseMessage response = await requestTask;

                // The connection to the proxy is the one the ConnectCallback established and the one that serves the
                // request, so the id reported on the request is exactly the one observable in the ConnectCallback.
                Assert.NotEqual(-1, connectCallbackId);
                Assert.NotNull(request.ConnectionId);
                Assert.Equal(connectCallbackId, request.ConnectionId.Value);
            });
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsTlsSupported))]
        public async Task ConnectionId_HttpsProxyTunnel_RequestReportsTunneledConnectionNotProxyTransport()
        {
            long connectCallbackId = -1;

            await LoopbackServer.CreateClientAndServerAsync(
                async proxyUri =>
                {
                    using var handler = new SocketsHttpHandler
                    {
                        Proxy = new WebProxy(proxyUri),
                    };
                    handler.SslOptions.RemoteCertificateValidationCallback = delegate { return true; };
                    handler.ConnectCallback = async (context, ct) =>
                    {
                        // For an HTTPS origin the proxy hop is a CONNECT tunnel: the ConnectCallback establishes the
                        // transport to the proxy, which carries the tunneled connection that actually serves the request.
                        connectCallbackId = context.ConnectionId;
                        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                        await socket.ConnectAsync(context.DnsEndPoint, ct);
                        return new NetworkStream(socket, ownsSocket: true);
                    };

                    using HttpClient client = new HttpClient(handler);

                    using var request = new HttpRequestMessage(HttpMethod.Get, "https://foo.bar/");
                    Assert.Null(request.ConnectionId);

                    using HttpResponseMessage response = await client.SendAsync(request);
                    Assert.Equal(HttpStatusCode.OK, response.StatusCode);

                    // The transport the ConnectCallback established is the CONNECT tunnel to the proxy; the request is
                    // served by a distinct connection layered over that tunnel, so the request reports a different id.
                    Assert.NotEqual(-1, connectCallbackId);
                    Assert.NotNull(request.ConnectionId);
                    Assert.NotEqual(connectCallbackId, request.ConnectionId.Value);
                },
                async server =>
                {
                    await server.AcceptConnectionAsync(async connection =>
                    {
                        // Read the plaintext CONNECT request and answer 200 to open the tunnel, then negotiate TLS
                        // with the client over the tunnel and serve the actual request.
                        await connection.ReadRequestHeaderAndSendResponseAsync();
                        await using LoopbackServer.Connection sslConnection = await LoopbackServer.Connection.CreateAsync(
                            null, connection.Stream, new LoopbackServer.Options { UseSsl = true });
                        await sslConnection.ReadRequestHeaderAndSendResponseAsync();
                    });
                });
        }

        [Fact]
        public void Properties_Roundtrips()
        {
            using (var handler = new SocketsHttpHandler())
            {
                IDictionary<string, object> props = handler.Properties;
                Assert.NotNull(props);
                Assert.Empty(props);

                props.Add("hello", "world");
                Assert.Equal(1, props.Count);
                Assert.Equal("world", props["hello"]);
            }
        }

        [Fact]
        public void Proxy_GetSet_Roundtrips()
        {
            using (var handler = new SocketsHttpHandler())
            {
                Assert.Null(handler.Proxy);

                var proxy = new WebProxy();
                handler.Proxy = proxy;
                Assert.Same(proxy, handler.Proxy);
            }
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsTlsSupported))]
        public void SslOptions_GetSet_Roundtrips()
        {
            using (var handler = new SocketsHttpHandler())
            {
                SslClientAuthenticationOptions options = handler.SslOptions;
                Assert.NotNull(options);

                Assert.True(options.AllowRenegotiation);
                Assert.Null(options.ApplicationProtocols);
                Assert.Equal(X509RevocationMode.NoCheck, options.CertificateRevocationCheckMode);
                Assert.Null(options.ClientCertificates);
                Assert.Equal(SslProtocols.None, options.EnabledSslProtocols);
                Assert.Equal(EncryptionPolicy.RequireEncryption, options.EncryptionPolicy);
                Assert.Null(options.LocalCertificateSelectionCallback);
                Assert.Null(options.RemoteCertificateValidationCallback);
                Assert.Null(options.TargetHost);

                Assert.Same(options, handler.SslOptions);

                var newOptions = new SslClientAuthenticationOptions();
                handler.SslOptions = newOptions;
                Assert.Same(newOptions, handler.SslOptions);
            }
        }

        [Fact]
        public void UseCookies_GetSet_Roundtrips()
        {
            using (var handler = new SocketsHttpHandler())
            {
                Assert.True(handler.UseCookies);

                handler.UseCookies = true;
                Assert.True(handler.UseCookies);

                handler.UseCookies = false;
                Assert.False(handler.UseCookies);
            }
        }

        [Fact]
        public void UseProxy_GetSet_Roundtrips()
        {
            using (var handler = new SocketsHttpHandler())
            {
                Assert.True(handler.UseProxy);

                handler.UseProxy = false;
                Assert.False(handler.UseProxy);

                handler.UseProxy = true;
                Assert.True(handler.UseProxy);
            }
        }

        [Fact]
        public void ConnectCallback_GetSet_Roundtrips()
        {
            using (var handler = new SocketsHttpHandler())
            {
                Assert.Null(handler.ConnectCallback);

                Func<SocketsHttpConnectionContext, CancellationToken, ValueTask<Stream>> f = (context, token) => default;

                handler.ConnectCallback = f;
                Assert.Equal(f, handler.ConnectCallback);

                handler.ConnectCallback = null;
                Assert.Null(handler.ConnectCallback);
            }
        }

        [Fact]
        public void PlaintextStreamFilter_GetSet_Roundtrips()
        {
            using (var handler = new SocketsHttpHandler())
            {
                Assert.Null(handler.PlaintextStreamFilter);

                Func<SocketsHttpPlaintextStreamFilterContext, CancellationToken, ValueTask<Stream>> f = (context, token) => default;

                handler.PlaintextStreamFilter = f;
                Assert.Equal(f, handler.PlaintextStreamFilter);

                handler.PlaintextStreamFilter = null;
                Assert.Null(handler.PlaintextStreamFilter);
            }
        }

        [Fact]
        public void InitialHttp2StreamWindowSize_GetSet_Roundtrips()
        {
            using var handler = new SocketsHttpHandler();
            Assert.Equal(HttpClientHandlerTestBase.DefaultInitialWindowSize, handler.InitialHttp2StreamWindowSize); // default value

            handler.InitialHttp2StreamWindowSize = 1048576;
            Assert.Equal(1048576, handler.InitialHttp2StreamWindowSize);

            handler.InitialHttp2StreamWindowSize = HttpClientHandlerTestBase.DefaultInitialWindowSize;
            Assert.Equal(HttpClientHandlerTestBase.DefaultInitialWindowSize, handler.InitialHttp2StreamWindowSize);
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(0)]
        [InlineData(65534)]
        [InlineData(32 * 1024 * 1024)]
        public void InitialHttp2StreamWindowSize_InvalidValue_ThrowsArgumentOutOfRangeException(int value)
        {
            using var handler = new SocketsHttpHandler();
            Assert.Throws<ArgumentOutOfRangeException>(() => handler.InitialHttp2StreamWindowSize = value);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(42)]
        [InlineData(int.MaxValue)]
        public void InitialHttp2MaxConcurrentStreams_GetSet_Roundtrips(int value)
        {
            using var handler = new SocketsHttpHandler();
            Assert.Equal(100, handler.InitialHttp2MaxConcurrentStreams); // default value

            handler.InitialHttp2MaxConcurrentStreams = value;
            Assert.Equal(value, handler.InitialHttp2MaxConcurrentStreams);

            handler.InitialHttp2MaxConcurrentStreams = 100;
            Assert.Equal(100, handler.InitialHttp2MaxConcurrentStreams);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        [InlineData(-42)]
        [InlineData(int.MinValue)]
        public void InitialHttp2MaxConcurrentStreams_InvalidValue_ThrowsArgumentOutOfRangeException(int value)
        {
            using var handler = new SocketsHttpHandler();
            Assert.Throws<ArgumentOutOfRangeException>(() => handler.InitialHttp2MaxConcurrentStreams = value);
            Assert.Equal(100, handler.InitialHttp2MaxConcurrentStreams);
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsTlsSupported))]
        [InlineData(false)]
        [InlineData(true)]
        public async Task AfterDisposeSendAsync_GettersUsable_SettersThrow(bool dispose)
        {
            using (var handler = new SocketsHttpHandler())
            {
                Type expectedExceptionType;
                if (dispose)
                {
                    handler.Dispose();
                    expectedExceptionType = typeof(ObjectDisposedException);
                }
                else
                {
                    using (var c = new HttpMessageInvoker(handler, disposeHandler: false))
                    {
                        await Assert.ThrowsAnyAsync<Exception>(() =>
                            c.SendAsync(new HttpRequestMessage(HttpMethod.Get, new Uri("http://www.some.example/shouldquicklyfail", UriKind.Absolute)), default));
                    }

                    expectedExceptionType = typeof(InvalidOperationException);
                }

                Assert.True(handler.AllowAutoRedirect);
                Assert.Equal(DecompressionMethods.None, handler.AutomaticDecompression);
                Assert.NotNull(handler.CookieContainer);
                Assert.Null(handler.Credentials);
                Assert.Null(handler.DefaultProxyCredentials);
                Assert.Equal(50, handler.MaxAutomaticRedirections);
                Assert.Equal(int.MaxValue, handler.MaxConnectionsPerServer);
                Assert.Equal(64, handler.MaxResponseHeadersLength);
                Assert.False(handler.PreAuthenticate);
                Assert.Equal(TimeSpan.FromMinutes(1), handler.PooledConnectionIdleTimeout);
                Assert.Equal(Timeout.InfiniteTimeSpan, handler.PooledConnectionLifetime);
                Assert.NotNull(handler.Properties);
                Assert.Null(handler.Proxy);
                Assert.NotNull(handler.SslOptions);
                Assert.True(handler.UseCookies);
                Assert.True(handler.UseProxy);
                Assert.Null(handler.ConnectCallback);
                Assert.Null(handler.PlaintextStreamFilter);
                Assert.Equal(HttpClientHandlerTestBase.DefaultInitialWindowSize, handler.InitialHttp2StreamWindowSize);
                Assert.Equal(100, handler.InitialHttp2MaxConcurrentStreams);

                Assert.Throws(expectedExceptionType, () => handler.AllowAutoRedirect = false);
                Assert.Throws(expectedExceptionType, () => handler.AutomaticDecompression = DecompressionMethods.GZip);
                Assert.Throws(expectedExceptionType, () => handler.CookieContainer = new CookieContainer());
                Assert.Throws(expectedExceptionType, () => handler.Credentials = new NetworkCredential("anotheruser", "anotherpassword"));
                Assert.Throws(expectedExceptionType, () => handler.DefaultProxyCredentials = new NetworkCredential("anotheruser", "anotherpassword"));
                Assert.Throws(expectedExceptionType, () => handler.MaxAutomaticRedirections = 2);
                Assert.Throws(expectedExceptionType, () => handler.MaxConnectionsPerServer = 2);
                Assert.Throws(expectedExceptionType, () => handler.MaxResponseHeadersLength = 2);
                Assert.Throws(expectedExceptionType, () => handler.PreAuthenticate = false);
                Assert.Throws(expectedExceptionType, () => handler.PooledConnectionIdleTimeout = TimeSpan.FromSeconds(2));
                Assert.Throws(expectedExceptionType, () => handler.PooledConnectionLifetime = TimeSpan.FromSeconds(2));
                Assert.Throws(expectedExceptionType, () => handler.Proxy = new WebProxy());
                Assert.Throws(expectedExceptionType, () => handler.SslOptions = new SslClientAuthenticationOptions());
                Assert.Throws(expectedExceptionType, () => handler.UseCookies = false);
                Assert.Throws(expectedExceptionType, () => handler.UseProxy = false);
                Assert.Throws(expectedExceptionType, () => handler.KeepAlivePingTimeout = TimeSpan.FromSeconds(5));
                Assert.Throws(expectedExceptionType, () => handler.KeepAlivePingDelay = TimeSpan.FromSeconds(5));
                Assert.Throws(expectedExceptionType, () => handler.KeepAlivePingPolicy = HttpKeepAlivePingPolicy.WithActiveRequests);
                Assert.Throws(expectedExceptionType, () => handler.ConnectCallback = (context, token) => default);
                Assert.Throws(expectedExceptionType, () => handler.PlaintextStreamFilter = (context, token) => default);
                Assert.Throws(expectedExceptionType, () => handler.InitialHttp2StreamWindowSize = 128 * 1024);
                Assert.Throws(expectedExceptionType, () => handler.InitialHttp2MaxConcurrentStreams = 1);
            }
        }
    }

    [SkipOnPlatform(TestPlatforms.Browser, "Headers.Location are not supported on Browser")]
    public sealed class SocketsHttpHandlerTest_LocationHeader
    {
        private static readonly byte[] s_redirectResponseBefore = Encoding.ASCII.GetBytes(
            "HTTP/1.1 301 Moved Permanently\r\n" +
            "Connection: close\r\n" +
            "Transfer-Encoding: chunked\r\n" +
            "Location: ");

        private static readonly byte[] s_redirectResponseAfter = Encoding.ASCII.GetBytes(
            "\r\n" +
            "Server: Loopback\r\n" +
            "\r\n" +
            "0\r\n\r\n");

        [Theory]
        // US-ASCII only
        [InlineData("http://a/", new byte[] { (byte)'h', (byte)'t', (byte)'t', (byte)'p', (byte)':', (byte)'/', (byte)'/', (byte)'a', (byte)'/' })]
        [InlineData("http://a/asdasd", new byte[] { (byte)'h', (byte)'t', (byte)'t', (byte)'p', (byte)':', (byte)'/', (byte)'/', (byte)'a', (byte)'/', (byte)'a', (byte)'s', (byte)'d', (byte)'a', (byte)'s', (byte)'d' })]
        // 2, 3, 4 byte UTF-8 characters
        [InlineData("http://a/\u00A2", new byte[] { (byte)'h', (byte)'t', (byte)'t', (byte)'p', (byte)':', (byte)'/', (byte)'/', (byte)'a', (byte)'/', 0xC2, 0xA2 })]
        [InlineData("http://a/\u20AC", new byte[] { (byte)'h', (byte)'t', (byte)'t', (byte)'p', (byte)':', (byte)'/', (byte)'/', (byte)'a', (byte)'/', 0xE2, 0x82, 0xAC })]
        [InlineData("http://a/\uD800\uDF48", new byte[] { (byte)'h', (byte)'t', (byte)'t', (byte)'p', (byte)':', (byte)'/', (byte)'/', (byte)'a', (byte)'/', 0xF0, 0x90, 0x8D, 0x88 })]
        // 3 Polish letters
        [InlineData("http://a/\u0105\u015B\u0107", new byte[] { (byte)'h', (byte)'t', (byte)'t', (byte)'p', (byte)':', (byte)'/', (byte)'/', (byte)'a', (byte)'/', 0xC4, 0x85, 0xC5, 0x9B, 0xC4, 0x87 })]
        // Negative cases - should be interpreted as ISO-8859-1
        // Invalid utf-8 sequence (continuation without start)
        [InlineData("http://a/%C2%80", new byte[] { (byte)'h', (byte)'t', (byte)'t', (byte)'p', (byte)':', (byte)'/', (byte)'/', (byte)'a', (byte)'/', 0b10000000 })]
        // Invalid utf-8 sequence (not allowed character)
        [InlineData("http://a/\u00C3\u0028", new byte[] { (byte)'h', (byte)'t', (byte)'t', (byte)'p', (byte)':', (byte)'/', (byte)'/', (byte)'a', (byte)'/', 0xC3, 0x28 })]
        // Incomplete utf-8 sequence
        [InlineData("http://a/\u00C2", new byte[] { (byte)'h', (byte)'t', (byte)'t', (byte)'p', (byte)':', (byte)'/', (byte)'/', (byte)'a', (byte)'/', 0xC2 })]
        public async Task LocationHeader_DecodesUtf8_Success(string expected, byte[] location)
        {
            await LoopbackServer.CreateClientAndServerAsync(async url =>
            {
                using (HttpClientHandler handler = new HttpClientHandler())
                {
                    handler.AllowAutoRedirect = false;

                    using (HttpClient client = new HttpClient(handler))
                    {
                        HttpResponseMessage response = await client.GetAsync(url);
                        Assert.Equal(expected, response.Headers.Location.ToString());
                    }
                }
            }, server => server.AcceptConnectionSendCustomResponseAndCloseAsync(PreperateResponseWithRedirect(location)));
        }

        private static byte[] PreperateResponseWithRedirect(byte[] location)
        {
            return s_redirectResponseBefore.Concat(location).Concat(s_redirectResponseAfter).ToArray();
        }
    }

    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.IsNotBrowser))]
    public sealed class SocketsHttpHandlerTest_Http2 : HttpClientHandlerTest_Http2
    {
        public SocketsHttpHandlerTest_Http2(ITestOutputHelper output) : base(output) { }

        [OuterLoop("Waits for the connection pool maintenance timer to fire.")]
        [ConditionalFact(typeof(SocketsHttpHandlerTest_Http2), nameof(SupportsAlpn))]
        public async Task ShouldEvictConnection_Http2ConnectionAtStreamLimit_EvictedWhileInFlightRequestsComplete()
        {
            const int MaxConcurrentStreams = 2;

            using Http2LoopbackServer server = Http2LoopbackServer.CreateServer();
            server.AllowMultipleConnections = true;

            var saturatedConnectionEvaluated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            long firstConnectionId = -1;

            using SocketsHttpHandler handler = CreateHandler();
            handler.ShouldEvictConnection = (context, _) =>
            {
                // Only one connection exists at this point, saturated with in-flight requests, so the first id we
                // observe is it. Evicting it verifies the callback runs for a connection that has reached its stream
                // limit and has active requests in flight (such a connection can no longer accept new streams, so the
                // pool routes new requests elsewhere).
                Interlocked.CompareExchange(ref firstConnectionId, context.ConnectionId, -1);
                bool evict = context.ConnectionId == Interlocked.Read(ref firstConnectionId);
                if (evict)
                {
                    saturatedConnectionEvaluated.TrySetResult();
                }
                return Task.FromResult(evict);
            };

            using HttpClient client = CreateHttpClient(handler);

            // Establish a connection and fill all of its stream slots with in-flight (unanswered) requests.
            var sendTasks = new List<Task<HttpResponseMessage>>();
            Http2LoopbackConnection connection0 = await PrepareConnection(server, client, MaxConcurrentStreams).ConfigureAwait(false);
            AcquireAllStreamSlots(server, client, sendTasks, MaxConcurrentStreams);
            int[] streamIds0 = await AcceptRequests(connection0, MaxConcurrentStreams).ConfigureAwait(false);

            // The connection is at its stream limit with active requests, yet the maintenance pass must still evaluate
            // and evict it.
            await saturatedConnectionEvaluated.Task.WaitAsync(TestHelper.PassingTestTimeout);

            // Even though the connection was evicted, its in-flight requests must complete normally.
            await SendResponses(connection0, streamIds0);
            await VerifySendTasks(sendTasks);

            // A subsequent request must be served on a brand new connection, because the first was evicted.
            Task<HttpResponseMessage> nextTask = client.GetAsync(server.Address);
            Http2LoopbackConnection connection1 = await server.EstablishConnectionAsync(timeout: null, ackTimeout: TimeSpan.FromSeconds(10),
                new SettingsEntry { SettingId = SettingId.MaxConcurrentStreams, Value = MaxConcurrentStreams }).WaitAsync(TestHelper.PassingTestTimeout);
            (int nextStreamId, _) = await connection1.ReadAndParseRequestHeaderAsync().WaitAsync(TestHelper.PassingTestTimeout);
            await connection1.SendDefaultResponseAsync(nextStreamId).WaitAsync(TestHelper.PassingTestTimeout);
            using HttpResponseMessage nextResponse = await nextTask.WaitAsync(TestHelper.PassingTestTimeout);
            Assert.True(nextResponse.IsSuccessStatusCode);
        }

        [ConditionalFact(typeof(SocketsHttpHandlerTest_Http2), nameof(SupportsAlpn))]
        public async Task Http2_MultipleConnectionsEnabled_ConnectionLimitNotReached_ConcurrentRequestsSuccessfullyHandled()
        {
            const int MaxConcurrentStreams = 2;

            using Http2LoopbackServer server = Http2LoopbackServer.CreateServer();
            using SocketsHttpHandler handler = CreateHandler();
            using HttpClient client = CreateHttpClient(handler);
            server.AllowMultipleConnections = true;

            List<Task<HttpResponseMessage>> sendTasks = new();
            List<Http2LoopbackConnection> connections = new();
            List<int> acceptedStreams = new();

            for (int i = 0; i < 3; i++)
            {
                Http2LoopbackConnection connection = await PrepareConnection(server, client, MaxConcurrentStreams).ConfigureAwait(false);
                connections.Add(connection);

                AcquireAllStreamSlots(server, client, sendTasks, MaxConcurrentStreams);

                acceptedStreams.AddRange(await AcceptRequests(connection, MaxConcurrentStreams).ConfigureAwait(false));
            }

            Assert.Equal(3 * MaxConcurrentStreams, acceptedStreams.Count);
            Assert.Equal(sendTasks.Count, acceptedStreams.Count);

            int responseIndex = 0;
            List<Task> responseTasks = new();
            foreach (Http2LoopbackConnection connection in connections)
            {
                for (int i = 0; i < MaxConcurrentStreams; i++)
                {
                    int streamId = acceptedStreams[responseIndex++];
                    responseTasks.Add(connection.SendDefaultResponseAsync(streamId));
                }
            }

            await TestHelper.WhenAllCompletedOrAnyFailed(responseTasks.ToArray()).ConfigureAwait(false);

            await VerifySendTasks(sendTasks).ConfigureAwait(false);
        }

        [ConditionalFact(typeof(SocketsHttpHandlerTest_Http2), nameof(SupportsAlpn))]
        public async Task Http2_MultipleConnectionsEnabled_ManyRequestsEnqueuedSimultaneously_SufficientConnectionsCreated()
        {
            // This is equal to Http2Connection.InitialMaxConcurrentStreams, which is the limit we impose before we have received the peer's initial SETTINGS frame.
            // Setting it to this value avoids any complexity that would occur from having to retry requests if the actual limit from the peer is lower.
            const int MaxConcurrentStreams = 100;

            const int ConnectionCount = 3;

            // Just enough to force the third connection to be created.
            const int RequestCount = (ConnectionCount - 1) * MaxConcurrentStreams + 1;

            using Http2LoopbackServer server = Http2LoopbackServer.CreateServer();
            server.AllowMultipleConnections = true;

            using SocketsHttpHandler handler = CreateHandler();
            using HttpClient client = CreateHttpClient(handler);

            List<Task<HttpResponseMessage>> sendTasks = new();

            AcquireAllStreamSlots(server, client, sendTasks, RequestCount);

            await using Http2LoopbackConnection c1 = await server.EstablishConnectionAsync(new SettingsEntry { SettingId = SettingId.MaxConcurrentStreams, Value = 100 });
            int[] streamIds1 = await AcceptRequests(c1, MaxConcurrentStreams);

            await using Http2LoopbackConnection c2 = await server.EstablishConnectionAsync(new SettingsEntry { SettingId = SettingId.MaxConcurrentStreams, Value = 100 });
            int[] streamIds2 = await AcceptRequests(c2, MaxConcurrentStreams);

            await using Http2LoopbackConnection c3 = await server.EstablishConnectionAsync(new SettingsEntry { SettingId = SettingId.MaxConcurrentStreams, Value = 100 });
            (int finalStreamId, _) = await c3.ReadAndParseRequestHeaderAsync();

            await SendResponses(c1, streamIds1);
            await SendResponses(c2, streamIds2);
            await c3.SendDefaultResponseAsync(finalStreamId);

            await VerifySendTasks(sendTasks);
        }

        [ConditionalFact(typeof(SocketsHttpHandlerTest_Http2), nameof(SupportsAlpn))]
        public async Task Http2_MultipleConnectionsEnabled_InfiniteRequestsCompletelyBlockOneConnection_RemainingRequestsAreHandledByNewConnection()
        {
            const int MaxConcurrentStreams = 2;

            using Http2LoopbackServer server = Http2LoopbackServer.CreateServer();
            using SocketsHttpHandler handler = CreateHandler();
            using HttpClient client = CreateHttpClient(handler);
            server.AllowMultipleConnections = true;

            List<Task<HttpResponseMessage>> sendTasks = new();

            Http2LoopbackConnection connection0 = await PrepareConnection(server, client, MaxConcurrentStreams).ConfigureAwait(false);
            AcquireAllStreamSlots(server, client, sendTasks, MaxConcurrentStreams);

            // Accept requests but don't send responses on connection 0
            int[] blockedStreamIds = await AcceptRequests(connection0, MaxConcurrentStreams).ConfigureAwait(false);

            Http2LoopbackConnection connection1 = await PrepareConnection(server, client, MaxConcurrentStreams).ConfigureAwait(false);
            AcquireAllStreamSlots(server, client, sendTasks, MaxConcurrentStreams);

            // Send responses on connection 1
            await SendResponses(connection1, await AcceptRequests(connection1, MaxConcurrentStreams).ConfigureAwait(false));

            // Send responses on connection 0
            await SendResponses(connection0, blockedStreamIds);

            await VerifySendTasks(sendTasks).ConfigureAwait(false);
        }

        [ConditionalFact(typeof(SocketsHttpHandlerTest_Http2), nameof(SupportsAlpn))]
        public async Task Http2_MultipleConnectionsEnabled_OpenAndCloseMultipleConnections_Success()
        {
            if (PlatformDetection.IsAndroid && (PlatformDetection.IsX86Process || PlatformDetection.IsX64Process))
            {
                throw new SkipTestException("Currently this test is failing on Android API 29 (used on Android-x64 and Android-x86 emulators)");
            }

            const int MaxConcurrentStreams = 2;
            using Http2LoopbackServer server = Http2LoopbackServer.CreateServer();
            server.AllowMultipleConnections = true;

            // Allow 5 connections through the ConnectCallback.
            SemaphoreSlim connectCallbackSemaphore = new(initialCount: 5);

            using SocketsHttpHandler handler = CreateHandler();

            handler.ConnectCallback = async (context, ct) =>
            {
                await connectCallbackSemaphore.WaitAsync(ct);

                return await DefaultConnectCallback(context.DnsEndPoint, ct);
            };

            using (HttpClient client = CreateHttpClient(handler))
            {
                List<Task<HttpResponseMessage>> sendTasks = new();

                Http2LoopbackConnection connection0 = await PrepareConnection(server, client, MaxConcurrentStreams).ConfigureAwait(false);
                AcquireAllStreamSlots(server, client, sendTasks, MaxConcurrentStreams);
                int[] streamIds0 = await AcceptRequests(connection0, MaxConcurrentStreams).ConfigureAwait(false);

                Http2LoopbackConnection connection1 = await PrepareConnection(server, client, MaxConcurrentStreams).ConfigureAwait(false);
                AcquireAllStreamSlots(server, client, sendTasks, MaxConcurrentStreams);
                int[] streamIds1 = await AcceptRequests(connection1, MaxConcurrentStreams).ConfigureAwait(false);

                Http2LoopbackConnection connection2 = await PrepareConnection(server, client, MaxConcurrentStreams).ConfigureAwait(false);
                AcquireAllStreamSlots(server, client, sendTasks, MaxConcurrentStreams);
                int[] streamIds2 = await AcceptRequests(connection2, MaxConcurrentStreams).ConfigureAwait(false);

                await TestHelper.WhenAllCompletedOrAnyFailed(
                    SendResponses(connection0, streamIds0),
                    SendResponses(connection1, streamIds1),
                    SendResponses(connection2, streamIds2))
                    .ConfigureAwait(false);

                await connection0.ShutdownIgnoringErrorsAsync(streamIds0[^1]).ConfigureAwait(false);
                await connection2.ShutdownIgnoringErrorsAsync(streamIds2[^1]).ConfigureAwait(false);

                // Fill all connection1's stream slots
                AcquireAllStreamSlots(server, client, sendTasks, MaxConcurrentStreams);
                streamIds1 = await AcceptRequests(connection1, MaxConcurrentStreams).ConfigureAwait(false);

                Http2LoopbackConnection connection3 = await PrepareConnection(server, client, MaxConcurrentStreams).ConfigureAwait(false);
                AcquireAllStreamSlots(server, client, sendTasks, MaxConcurrentStreams);
                int[] streamIds3 = await AcceptRequests(connection3, MaxConcurrentStreams).ConfigureAwait(false);

                Http2LoopbackConnection connection4 = await PrepareConnection(server, client, MaxConcurrentStreams).ConfigureAwait(false);
                AcquireAllStreamSlots(server, client, sendTasks, MaxConcurrentStreams);
                int[] streamIds4 = await AcceptRequests(connection4, MaxConcurrentStreams).ConfigureAwait(false);

                await TestHelper.WhenAllCompletedOrAnyFailed(
                   SendResponses(connection1, streamIds1),
                   SendResponses(connection3, streamIds3),
                   SendResponses(connection4, streamIds4))
                   .ConfigureAwait(false);

                await VerifySendTasks(sendTasks).ConfigureAwait(false);
            }
        }

        [ConditionalFact(typeof(SocketsHttpHandlerTest_Http2), nameof(SupportsAlpn))]
        [OuterLoop("Incurs long delay")]
        public async Task Http2_MultipleConnectionsEnabled_IdleConnectionTimeoutExpired_ConnectionRemovedAndNewCreated()
        {
            const int MaxConcurrentStreams = 2;
            using Http2LoopbackServer server = Http2LoopbackServer.CreateServer();
            server.AllowMultipleConnections = true;

            SemaphoreSlim connectCallbackSemaphore = new(initialCount: 2);

            using SocketsHttpHandler handler = CreateHandler();
            handler.PooledConnectionIdleTimeout = TimeSpan.FromSeconds(20);

            handler.ConnectCallback = async (context, ct) =>
            {
                await connectCallbackSemaphore.WaitAsync(ct);

                return await DefaultConnectCallback(context.DnsEndPoint, ct);
            };

            using (HttpClient client = CreateHttpClient(handler))
            {
                List<Task<HttpResponseMessage>> sendTasks0 = new();
                List<Task<HttpResponseMessage>> sendTasks1 = new();
                List<Task<HttpResponseMessage>> sendTasks2 = new();

                Http2LoopbackConnection connection0 = await PrepareConnection(server, client, MaxConcurrentStreams).ConfigureAwait(false);
                AcquireAllStreamSlots(server, client, sendTasks0, MaxConcurrentStreams);
                int[] streamIds0 = await AcceptRequests(connection0, MaxConcurrentStreams).ConfigureAwait(false);

                Http2LoopbackConnection connection1 = await PrepareConnection(server, client, MaxConcurrentStreams).ConfigureAwait(false);
                AcquireAllStreamSlots(server, client, sendTasks1, MaxConcurrentStreams);
                await SendResponses(connection1, await AcceptRequests(connection1, MaxConcurrentStreams).ConfigureAwait(false));

                // Complete all the requests on connection1.
                await VerifySendTasks(sendTasks1).ConfigureAwait(false);

                // Wait until the idle connection timeout expires.
                await connection1.WaitForClientDisconnectAsync(false).WaitAsync(TestHelper.PassingTestTimeout).ConfigureAwait(false);

                Assert.True(connection1.IsInvalid);
                Assert.False(connection0.IsInvalid);

                // Due to a race condition in how a new Http2 connection is returned to the pool, we may have started a third connection attempt in the background.
                // We were blocking such attempts from going through to the Socket layer until now to avoid having to deal with the extra connect when accepting connection2 below.
                // Allow the third connection through the ConnectCallback now.
                connectCallbackSemaphore.Release();

                Http2LoopbackConnection connection2 = await PrepareConnection(server, client, MaxConcurrentStreams).ConfigureAwait(false);
                AcquireAllStreamSlots(server, client, sendTasks2, MaxConcurrentStreams);
                await SendResponses(connection2, await AcceptRequests(connection2, MaxConcurrentStreams).ConfigureAwait(false));

                // Make sure connection0 is still alive.
                await SendResponses(connection0, streamIds0).ConfigureAwait(false);

                await VerifySendTasks(sendTasks0).ConfigureAwait(false);
                await VerifySendTasks(sendTasks2).ConfigureAwait(false);
            }
        }

        [ConditionalFact(typeof(SocketsHttpHandlerTest_Http2), nameof(SupportsAlpn))]
        public async Task Http2_ServerAdvertisesLowMaxConcurrentStreams_PoolMemorizesValueAcrossConnections()
        {
            // The server advertises a stream limit of 1 and serves a single request per connection.
            // Without memoization, every newly created connection would optimistically allow up to
            // InitialMaxConcurrentStreams (100) streams before observing the SETTINGS frame, the
            // server would mark the extras as not-processed, and the per-request retry
            // budget would be exhausted long before all 10 requests completed.
            const int MaxConcurrentStreams = 1;
            const int RequestCount = 10;

            Http2LoopbackServer server = Http2LoopbackServer.CreateServer();
            server.AllowMultipleConnections = true;

            using SocketsHttpHandler handler = CreateHandler();
            using HttpClient client = CreateHttpClient(handler);

            Task<HttpResponseMessage>[] sendTasks = new Task<HttpResponseMessage>[RequestCount];
            for (int i = 0; i < RequestCount; i++)
            {
                sendTasks[i] = client.GetAsync(server.Address);
            }

            List<(Http2LoopbackConnection conn, int streamId)> firstStreams = new();
            using SemaphoreSlim firstStreamReady = new(0);
            List<Task> connectionTasks = new();

            async Task ServeConnectionAsync(Http2LoopbackConnection conn)
            {
                bool gotFirst = false;
                try
                {
                    while (true)
                    {
                        (int streamId, _) = await conn.ReadAndParseRequestHeaderAsync().ConfigureAwait(false);
                        if (!gotFirst)
                        {
                            gotFirst = true;
                            lock (firstStreams) firstStreams.Add((conn, streamId));
                            firstStreamReady.Release();
                        }
                        else
                        {
                            await conn.WriteFrameAsync(
                                new RstStreamFrame(FrameFlags.None, (int)ProtocolErrors.REFUSED_STREAM, streamId)).ConfigureAwait(false);
                        }
                    }
                }
                catch
                {
                    // Connection closed/aborted; nothing more to do.
                }
            }

            Task acceptTask = Task.Run(async () =>
            {
                try
                {
                    while (true)
                    {
                        Http2LoopbackConnection conn = await server.EstablishConnectionAsync(
                            new SettingsEntry { SettingId = SettingId.MaxConcurrentStreams, Value = MaxConcurrentStreams }).ConfigureAwait(false);
                        lock (connectionTasks) connectionTasks.Add(Task.Run(() => ServeConnectionAsync(conn)));
                    }
                }
                catch
                {
                    // Server disposed; stop accepting.
                }
            });

            // Expect RequestCount fresh connections (one per request) and a first stream on each.
            for (int i = 0; i < RequestCount; i++)
            {
                await firstStreamReady.WaitAsync(TestHelper.PassingTestTimeout).ConfigureAwait(false);
            }

            foreach ((Http2LoopbackConnection conn, int streamId) in firstStreams)
            {
                await conn.SendDefaultResponseAsync(streamId).ConfigureAwait(false);
            }

            await VerifySendTasks(sendTasks).ConfigureAwait(false);

            server.Dispose();
            await acceptTask.ConfigureAwait(false);
            await Task.WhenAll(connectionTasks).ConfigureAwait(false);
        }

        [ConditionalTheory(typeof(SocketsHttpHandlerTest_Http2), nameof(SupportsAlpn))]
        [InlineData(1)]
        [InlineData(3)]
        public async Task InitialHttp2MaxConcurrentStreams_LimitsStreamsUsedBeforeSettingsFrameIsReceived(int initialLimit)
        {
            const int RequestCount = 5;

            using Http2LoopbackServer server = Http2LoopbackServer.CreateServer();

            using SocketsHttpHandler handler = CreateHandler();
            handler.EnableMultipleHttp2Connections = false;
            handler.InitialHttp2MaxConcurrentStreams = initialLimit;
            using HttpClient client = CreateHttpClient(handler);

            var sendTasks = new List<Task<HttpResponseMessage>>();
            AcquireAllStreamSlots(server, client, sendTasks, RequestCount);

            await using Http2LoopbackConnection connection = await server.AcceptConnectionAsync().WaitAsync(TestHelper.PassingTestTimeout);

            // Read the client's SETTINGS frame, but don't send ours yet.
            await connection.ReadSettingsAsync().WaitAsync(TestHelper.PassingTestTimeout);

            // Only 'initialLimit' requests may be sent before we advertise our own limit.
            var streamIds = new List<int>(await AcceptRequests(connection, initialLimit));
            await AssertNoRequestHeadersSentAsync(connection);

            // Advertise a higher limit. The remaining requests should now be sent.
            await connection.SendSettingsAsync(ackTimeout: null, [new SettingsEntry { SettingId = SettingId.MaxConcurrentStreams, Value = 100 }]);

            streamIds.AddRange(await AcceptRequests(connection, RequestCount - initialLimit));

            await SendResponses(connection, streamIds);
            await VerifySendTasks(sendTasks);
        }

        [ConditionalFact(typeof(SocketsHttpHandlerTest_Http2), nameof(SupportsAlpn))]
        public async Task InitialHttp2MaxConcurrentStreams_HigherServerLimit_NotMemorizedForNewConnections()
        {
            const int InitialLimit = 1;

            // The server advertises more streams than we're configured to start with.
            // We must not memorize that higher value - the property is the upper bound for every new connection.
            await TestMaxConcurrentStreamsMemoizationAsync(InitialLimit, [100], expectedStreamsOnNewConnection: InitialLimit);
        }

        [ConditionalFact(typeof(SocketsHttpHandlerTest_Http2), nameof(SupportsAlpn))]
        public async Task InitialHttp2MaxConcurrentStreams_LowerServerLimit_MemorizedForNewConnections()
        {
            const int ServerLimit = 2;

            // The server advertised fewer streams than we're configured to start with, so we remember the lower value.
            await TestMaxConcurrentStreamsMemoizationAsync(initialLimit: 5, [ServerLimit], expectedStreamsOnNewConnection: ServerLimit);
        }

        [ConditionalFact(typeof(SocketsHttpHandlerTest_Http2), nameof(SupportsAlpn))]
        public async Task InitialHttp2MaxConcurrentStreams_LowerServerLimitFollowedByHigherOne_LowerLimitStaysMemorized()
        {
            const int LowerServerLimit = 2;

            // A subsequent connection where the server advertises more streams than we're configured to start with
            // must not undo the lower limit we memorized before.
            await TestMaxConcurrentStreamsMemoizationAsync(initialLimit: 5, [LowerServerLimit, 100], expectedStreamsOnNewConnection: LowerServerLimit);
        }

        private async Task TestMaxConcurrentStreamsMemoizationAsync(int initialLimit, uint[] serverLimits, int expectedStreamsOnNewConnection)
        {
            const int RequestCount = 6;

            using Http2LoopbackServer server = Http2LoopbackServer.CreateServer();
            server.AllowMultipleConnections = true;

            using SocketsHttpHandler handler = CreateHandler();
            handler.EnableMultipleHttp2Connections = false;
            handler.InitialHttp2MaxConcurrentStreams = initialLimit;
            using HttpClient client = CreateHttpClient(handler);

            // Establish connections where the server advertises its limit, then shut them down.
            foreach (uint serverLimit in serverLimits)
            {
                Task<HttpResponseMessage> warmUpTask = client.GetAsync(server.Address);

                Http2LoopbackConnection warmUpConnection = await server.EstablishConnectionAsync(timeout: null, ackTimeout: TimeSpan.FromSeconds(10),
                    new SettingsEntry { SettingId = SettingId.MaxConcurrentStreams, Value = serverLimit }).WaitAsync(TestHelper.PassingTestTimeout);

                (int warmUpStreamId, _) = await warmUpConnection.ReadAndParseRequestHeaderAsync().WaitAsync(TestHelper.PassingTestTimeout);
                await warmUpConnection.SendDefaultResponseAsync(warmUpStreamId).WaitAsync(TestHelper.PassingTestTimeout);
                using (HttpResponseMessage warmUpResponse = await warmUpTask.WaitAsync(TestHelper.PassingTestTimeout))
                {
                    Assert.True(warmUpResponse.IsSuccessStatusCode);
                }

                await warmUpConnection.ShutdownIgnoringErrorsAsync(warmUpStreamId).WaitAsync(TestHelper.PassingTestTimeout);
                await warmUpConnection.DisposeAsync();
            }

            // The next requests must be served by a new connection, which starts off with the memorized limit.
            var sendTasks = new List<Task<HttpResponseMessage>>();
            AcquireAllStreamSlots(server, client, sendTasks, RequestCount);

            await using Http2LoopbackConnection connection = await server.AcceptConnectionAsync().WaitAsync(TestHelper.PassingTestTimeout);
            await connection.ReadSettingsAsync().WaitAsync(TestHelper.PassingTestTimeout);

            var streamIds = new List<int>(await AcceptRequests(connection, expectedStreamsOnNewConnection));
            await AssertNoRequestHeadersSentAsync(connection);

            await connection.SendSettingsAsync(ackTimeout: null, [new SettingsEntry { SettingId = SettingId.MaxConcurrentStreams, Value = 100 }]);

            streamIds.AddRange(await AcceptRequests(connection, RequestCount - expectedStreamsOnNewConnection));

            await SendResponses(connection, streamIds);
            await VerifySendTasks(sendTasks);
        }

        private static async Task AssertNoRequestHeadersSentAsync(Http2LoopbackConnection connection)
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

            while (true)
            {
                Frame frame;
                try
                {
                    frame = await connection.ReadFrameAsync(cts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                Assert.NotNull(frame);
                Assert.NotEqual(FrameType.Headers, frame.Type);
            }
        }

        [ConditionalFact(typeof(SocketsHttpHandlerTest_Http2), nameof(SupportsAlpn))]
        public async Task Http2_SettingInFlightLimitExceeded()
        {
            // test that client abort connection when server send too much PING/SETTINGs while not processing ACK replies

            await Http2LoopbackServer.CreateClientAndServerAsync(
                async uri =>
                {
                    using HttpClient client = CreateHttpClient();

                    Exception e = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(uri));
                    Assert.True(e.Message.StartsWith(SR.net_http_http2_frame_limit_exceeded), "Bad Exception Message");

                    // test that we can open connection after failure
                    await client.GetAsync(uri);
                },
                async server =>
                {
                    server.AllowMultipleConnections = true;

                    await using Http2LoopbackConnection con = await server.AcceptConnectionAsync();
                    while (true)
                    {
                        try
                        {
                            await con.WriteFrameAsync(new Frame(0, FrameType.Settings, FrameFlags.None, 0));
                        }
                        catch (IOException)
                        {
                            break;
                        }
                    }

                    // second connection will be more lucky
                    await server.AcceptConnectionSendResponseAndCloseAsync(HttpStatusCode.OK, "ok");
                });
        }

        [ConditionalFact(typeof(SocketsHttpHandlerTest_Http2), nameof(SupportsAlpn))]
        public async Task Http2_PingInFlightLimitExceeded()
        {
            // almost exhaust client queue and test that following asynchronous PING issued by client trips

            BlockedWriteNetworkStream? clientNetStream = null;

            await Http2LoopbackServer.CreateClientAndServerAsync(
                async uri =>
                {
                    using HttpClientHandler handler = CreateHttpClientHandler(allowAllCertificates: true);
                    SocketsHttpHandler socketsHandler = GetUnderlyingSocketsHttpHandler(handler);

                    socketsHandler.ConnectCallback += async (ctx, ct) =>
                    {
                        DnsEndPoint dnsEndPoint = ctx.DnsEndPoint;
                        IPAddress[] addresses = await Dns.GetHostAddressesAsync(dnsEndPoint.Host, dnsEndPoint.AddressFamily, ct);

                        var s = new Socket(SocketType.Stream, ProtocolType.Tcp);
                        await s.ConnectAsync(addresses, dnsEndPoint.Port, ct);

                        clientNetStream = new BlockedWriteNetworkStream(s, true);
                        return clientNetStream;
                    };
                    socketsHandler.KeepAlivePingDelay = TimeSpan.FromSeconds(1);
                    socketsHandler.KeepAlivePingPolicy = HttpKeepAlivePingPolicy.Always;
                    socketsHandler.KeepAlivePingTimeout = TimeSpan.MaxValue;

                    using HttpClient client = CreateHttpClient(handler);
                    client.DefaultRequestVersion = HttpVersion.Version20;
                    client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact;

                    Exception e = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(uri));
                    Assert.True(e.Message.StartsWith(SR.net_http_http2_frame_limit_exceeded), "Bad Exception Message");

                    // test that we can connect new connection after fail
                    await client.GetAsync(uri);
                },
                async server =>
                {
                    server.AllowMultipleConnections = true;

                    await using Http2LoopbackConnection con = await server.AcceptConnectionAsync();

                    // wait for initial frames from client
                    await con.ReadSettingsAsync();
                    await con.ReadRequestHeaderAsync();
                    PingFrame firstPing = await con.ReadPingAsync();

                    long writeCntBeforeSettingsAck = clientNetStream.StartBlocking();

                    // ACK for following SETTINGS will attemp flushing queue on client side and block its processing
                    await con.WriteFrameAsync(new SettingsFrame());

                    // wait before client attemp to send ACK and channel get blocked.
                    // Without this wait it may combine SETTINGs ACK and following PING ACKs into
                    // single buffer which will cause dequeueing them from queue and we fail to
                    // preload queue to expect 1000 entries as required by test later.
                    while (clientNetStream.WriteCallCount == writeCntBeforeSettingsAck)
                    {
                        await Task.Delay(50);
                    }

                    // fill the client queue with replies to PING, 1000 exactly fit the queue
                    for (long i = 0; i < 1000; i++)
                    {
                        await con.WriteFrameAsync(new PingFrame(i, FrameFlags.None, 0));
                    }

                    // now confirm ping we received soon after initiating connection to eneble new heart beat ping
                    // this should trip and close connection
                    await con.WriteFrameAsync(new PingFrame(firstPing.Data, FrameFlags.Ack, 0));

                    // test that server/client are operational after failure
                    await server.AcceptConnectionSendResponseAndCloseAsync();
                }, new Http2Options()
                {
                    UseSsl = false, // SSL introduce buffering which supress effect of blocking
                    EnableTransparentPingResponse = false // need to observe initial ping
                });
        }

        private class BlockedWriteNetworkStream : NetworkStream
        {
            private object _lock = new object();
            private bool _block;
            private long _writes;

            public long WriteCallCount
            {
                get
                {
                    lock (_lock)
                    {
                        return _writes;
                    }
                }
            }

            public BlockedWriteNetworkStream(Socket socket, bool ownsSocket) : base(socket, ownsSocket) { }

            public long StartBlocking()
            {
                lock (_lock)
                {
                    _block = true;
                    return _writes;
                }
            }

            public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
                WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

            public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
            {
                bool block;
                lock (_lock)
                {
                    _writes++;
                    block = _block;
                }

                if (block)
                {
                    await Task.Delay(TimeSpan.FromDays(1), cancellationToken);
                    throw new Exception("Long delay was canceled early");
                }

                await base.WriteAsync(buffer, cancellationToken);
            }
        }

        private async Task VerifySendTasks(IReadOnlyList<Task<HttpResponseMessage>> sendTasks)
        {
            await TestHelper.WhenAllCompletedOrAnyFailed(sendTasks.ToArray()).ConfigureAwait(false);

            foreach (Task<HttpResponseMessage> sendTask in sendTasks)
            {
                using HttpResponseMessage response = await sendTask.ConfigureAwait(false);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }
        }

        private static SocketsHttpHandler CreateHandler() => new SocketsHttpHandler
        {
            EnableMultipleHttp2Connections = true,
            EnableMultipleHttp3Connections = true,
            PooledConnectionIdleTimeout = TimeSpan.FromHours(1),
            PooledConnectionLifetime = TimeSpan.FromHours(1),
            SslOptions = { RemoteCertificateValidationCallback = delegate { return true; } }
        };

        private async Task<Http2LoopbackConnection> PrepareConnection(Http2LoopbackServer server, HttpClient client, uint maxConcurrentStreams)
        {
            Assert.True(maxConcurrentStreams > 0);

            Task<HttpResponseMessage> warmUpTask = client.GetAsync(server.Address);

            var concurrentStreamsSetting = new SettingsEntry { SettingId = SettingId.MaxConcurrentStreams, Value = maxConcurrentStreams };

            Http2LoopbackConnection connection = await server.EstablishConnectionAsync(timeout: null, ackTimeout: TimeSpan.FromSeconds(10), concurrentStreamsSetting)
                .WaitAsync(TestHelper.PassingTestTimeout).ConfigureAwait(false);

            (int streamId, _) = await connection.ReadAndParseRequestHeaderAsync().WaitAsync(TestHelper.PassingTestTimeout).ConfigureAwait(false);
            await connection.SendDefaultResponseAsync(streamId).WaitAsync(TestHelper.PassingTestTimeout).ConfigureAwait(false);

            using HttpResponseMessage response = await warmUpTask.WaitAsync(TestHelper.PassingTestTimeout).ConfigureAwait(false);
            Assert.True(response.IsSuccessStatusCode);

            // SocketsHttpHandler.Http2Connection will always ACK the initial settings frame before responding to requests.
            return connection;
        }

        private static void AcquireAllStreamSlots(Http2LoopbackServer server, HttpClient client, List<Task<HttpResponseMessage>> sendTasks, uint maxConcurrentStreams)
        {
            for (int i = 0; i < maxConcurrentStreams; i++)
            {
                sendTasks.Add(client.GetAsync(server.Address));
            }
        }

        private async Task<int[]> AcceptRequests(Http2LoopbackConnection connection, int requestCount)
        {
            int[] streamIds = new int[requestCount];

            for (int i = 0; i < streamIds.Length; i++)
            {
                (int streamId, _) = await connection.ReadAndParseRequestHeaderAsync().WaitAsync(TestHelper.PassingTestTimeout).ConfigureAwait(false);
                streamIds[i] = streamId;
            }

            return streamIds;
        }

        private async Task SendResponses(Http2LoopbackConnection connection, IEnumerable<int> streamIds)
        {
            foreach (int streamId in streamIds)
            {
                await connection.SendDefaultResponseAsync(streamId).WaitAsync(TestHelper.PassingTestTimeout).ConfigureAwait(false);
            }
        }
    }

    public abstract class SocketsHttpHandlerTest_ConnectCallback : HttpClientHandlerTestBase
    {
        public SocketsHttpHandlerTest_ConnectCallback(ITestOutputHelper output) : base(output) { }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task ConnectCallback_ContextHasCorrectProperties_Success(bool syncRequest, bool syncCallback)
        {
            if (syncRequest && UseVersion > HttpVersion.Version11)
            {
                // Sync requests are only supported on 1.x
                return;
            }

            if (syncRequest && PlatformDetection.IsMobile)
            {
                // Sync requests are not supported on mobile platforms
                return;
            }

            if (syncCallback && PlatformDetection.IsWasi)
            {
                // Synchronous socket operations are not supported on WASI
                return;
            }

            await LoopbackServerFactory.CreateClientAndServerAsync(
                async uri =>
                {
                    HttpRequestMessage requestMessage = new HttpRequestMessage(HttpMethod.Get, uri);
                    requestMessage.Version = UseVersion;
                    requestMessage.VersionPolicy = HttpVersionPolicy.RequestVersionExact;

                    using HttpClientHandler handler = CreateHttpClientHandler(allowAllCertificates: true);
                    var socketsHandler = (SocketsHttpHandler)GetUnderlyingSocketsHttpHandler(handler);
                    socketsHandler.ConnectCallback = async (context, token) =>
                    {
                        Assert.Equal(uri.Host, context.DnsEndPoint.Host);
                        Assert.Equal(uri.Port, context.DnsEndPoint.Port);
                        Assert.Equal(requestMessage, context.InitialRequestMessage);

                        var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                        if (syncCallback)
                        {
                            s.Connect(context.DnsEndPoint);
                        }
                        else
                        {
                            await s.ConnectAsync(context.DnsEndPoint, token);
                            await Task.Delay(1); // to increase the chances of the whole operation completing asynchronously, without consuming too much additional time
                        }
                        return new NetworkStream(s, ownsSocket: true);
                    };

                    using HttpClient client = CreateHttpClient(handler);

                    HttpResponseMessage response = await (syncRequest ?
                        Task.Run(() => client.Send(requestMessage)) :
                        client.SendAsync(requestMessage));
                    Assert.Equal("foo", await response.Content.ReadAsStringAsync());
                },
                async server =>
                {
                    await server.AcceptConnectionSendResponseAndCloseAsync(content: "foo");
                });
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task ConnectCallback_BindLocalAddress_Success(bool useSsl)
        {
            if (useSsl && !PlatformDetection.IsTlsSupported)
            {
                // TLS is not supported on this platform
                return;
            }

            GenericLoopbackOptions options = new GenericLoopbackOptions() { UseSsl = useSsl };

            await LoopbackServerFactory.CreateClientAndServerAsync(
                async uri =>
                {
                    using HttpClientHandler handler = CreateHttpClientHandler(allowAllCertificates: true);
                    var socketsHandler = (SocketsHttpHandler)GetUnderlyingSocketsHttpHandler(handler);
                    socketsHandler.ConnectCallback = async (context, token) =>
                    {
                        Socket s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                        s.Bind(new IPEndPoint(IPAddress.Loopback, 0));
                        await s.ConnectAsync(context.DnsEndPoint, token);
                        s.NoDelay = true;
                        return new NetworkStream(s, ownsSocket: true);
                    };

                    using HttpClient client = CreateHttpClient(handler);
                    client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact;

                    string response = await client.GetStringAsync(uri);
                    Assert.Equal("foo", response);
                },
                async server =>
                {
                    await server.AcceptConnectionSendResponseAndCloseAsync(content: "foo");
                }, options: options);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task ConnectCallback_UseMemoryBuffer_Success(bool useSsl)
        {
            if (useSsl && !PlatformDetection.IsTlsSupported)
            {
                // TLS is not supported on this platform
                return;
            }

            (Stream clientStream, Stream serverStream) = ConnectedStreams.CreateBidirectional();

            GenericLoopbackOptions options = new GenericLoopbackOptions() { UseSsl = useSsl };

            Task serverTask = Task.Run(async () =>
            {
                await using GenericLoopbackConnection loopbackConnection = await LoopbackServerFactory.CreateConnectionAsync(socket: null, serverStream, options);
                await loopbackConnection.InitializeConnectionAsync();

                HttpRequestData requestData = await loopbackConnection.ReadRequestDataAsync();
                await loopbackConnection.SendResponseAsync(content: "foo");

                Assert.Equal("/foo", requestData.Path);
            });

            Task clientTask = Task.Run(async () =>
            {
                using HttpClientHandler handler = CreateHttpClientHandler(allowAllCertificates: true);
                var socketsHandler = (SocketsHttpHandler)GetUnderlyingSocketsHttpHandler(handler);
                socketsHandler.ConnectCallback = (context, token) => new ValueTask<Stream>(clientStream);

                using HttpClient client = CreateHttpClient(handler);
                client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact;

                string response = await client.GetStringAsync($"{(options.UseSsl ? "https" : "http")}://nowhere.invalid/foo");
                Assert.Equal("foo", response);
            });

            await new[] { serverTask, clientTask }.WhenAllOrAnyFailed(60_000);
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.SupportsUnixDomainSocketBinding))]
        [InlineData(true)]
        [InlineData(false)]
        public async Task ConnectCallback_UseUnixDomainSocket_Success(bool useSsl)
        {
            if (useSsl && !PlatformDetection.IsTlsSupported)
            {
                // TLS is not supported on this platform
                return;
            }

            GenericLoopbackOptions options = new GenericLoopbackOptions() { UseSsl = useSsl };

            string guid = $"{Guid.NewGuid():N}";
            string socketDirectory = PlatformDetection.UnixDomainSocketDirectory;
            if (PlatformDetection.IsiOS || PlatformDetection.IstvOS)
            {
                // Keep the name short for app container paths, and avoid an all-numeric URI host.
                guid = "s" + guid.Substring(0, 7);
            }
            string socketPath = Path.Combine(socketDirectory, guid);
            UnixDomainSocketEndPoint serverEP = new UnixDomainSocketEndPoint(socketPath);
            using Socket listenSocket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            listenSocket.Bind(serverEP);
            listenSocket.Listen();

            try
            {
                using HttpClientHandler handler = CreateHttpClientHandler(allowAllCertificates: true);
                var socketsHandler = (SocketsHttpHandler)GetUnderlyingSocketsHttpHandler(handler);
                socketsHandler.ConnectCallback = async (context, token) =>
                {
                    string hostname = context.DnsEndPoint.Host;
                    UnixDomainSocketEndPoint clientEP = new UnixDomainSocketEndPoint(Path.Combine(socketDirectory, hostname));

                    Socket clientSocket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                    await clientSocket.ConnectAsync(clientEP);

                    return new NetworkStream(clientSocket, ownsSocket: true);
                };

                using (HttpClient client = CreateHttpClient(handler))
                {
                    client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact;

                    Task<string> clientTask = client.GetStringAsync($"{(options.UseSsl ? "https" : "http")}://{guid}/foo");

                    Socket serverSocket = await listenSocket.AcceptAsync();
                    await using (GenericLoopbackConnection loopbackConnection = await LoopbackServerFactory.CreateConnectionAsync(socket: null, new NetworkStream(serverSocket, ownsSocket: true), options))
                    {
                        await loopbackConnection.InitializeConnectionAsync();

                        HttpRequestData requestData = await loopbackConnection.ReadRequestDataAsync();
                        Assert.Equal("/foo", requestData.Path);

                        await loopbackConnection.SendResponseAsync(content: "foo");

                        string response = await clientTask;
                        Assert.Equal("foo", response);

                        // Dispose client before loopback connection to ensure clean HTTP/2 shutdown.
                        client.Dispose();
                        handler.Dispose();
                    }
                }
            }
            finally
            {
                try { File.Delete(socketPath); } catch { }
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task ConnectCallback_ConnectionPrefix_Success(bool useSsl)
        {
            if (useSsl && !PlatformDetection.IsTlsSupported)
            {
                // TLS is not supported on this platform
                return;
            }

            GenericLoopbackOptions options = new GenericLoopbackOptions() { UseSsl = useSsl };

            byte[] RequestPrefix = "request prefix\r\n"u8.ToArray();
            byte[] ResponsePrefix = "response prefix\r\n"u8.ToArray();

            Socket listenSocket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            listenSocket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            listenSocket.Listen();

            using HttpClientHandler handler = CreateHttpClientHandler(allowAllCertificates: useSsl);
            var socketsHandler = (SocketsHttpHandler)GetUnderlyingSocketsHttpHandler(handler);
            socketsHandler.ConnectCallback = async (context, token) =>
            {
                Stream clientStream = await DefaultConnectCallback(listenSocket.LocalEndPoint, token);

                await clientStream.WriteAsync(RequestPrefix);

                byte[] buffer = new byte[ResponsePrefix.Length];
                await clientStream.ReadAsync(buffer);
                Assert.True(buffer.SequenceEqual(ResponsePrefix));

                return clientStream;
            };

            using HttpClient client = CreateHttpClient(handler);
            client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact;

            Task<string> clientTask = client.GetStringAsync($"{(options.UseSsl ? "https" : "http")}://nowhere.invalid/foo");

            Socket serverSocket = await listenSocket.AcceptAsync();
            Stream serverStream = new NetworkStream(serverSocket, ownsSocket: true);

            byte[] buffer = new byte[RequestPrefix.Length];
            await serverStream.ReadAsync(buffer);
            Assert.True(buffer.SequenceEqual(RequestPrefix));

            await serverStream.WriteAsync(ResponsePrefix);

            await using GenericLoopbackConnection loopbackConnection = await LoopbackServerFactory.CreateConnectionAsync(socket: null, serverStream, options);
            await loopbackConnection.InitializeConnectionAsync();

            HttpRequestData requestData = await loopbackConnection.ReadRequestDataAsync();
            Assert.Equal("/foo", requestData.Path);

            await loopbackConnection.SendResponseAsync(content: "foo");

            string response = await clientTask;
            Assert.Equal("foo", response);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task ConnectCallback_StreamThrowsOnWrite_ExceptionAndStreamDisposed(bool useSsl)
        {
            if (useSsl && !PlatformDetection.IsTlsSupported)
            {
                // TLS is not supported on this platform
                return;
            }

            const string ExceptionMessage = "THROWONWRITE";

            bool disposeCalled = false;

            using HttpClientHandler handler = CreateHttpClientHandler(allowAllCertificates: useSsl);
            var socketsHandler = (SocketsHttpHandler)GetUnderlyingSocketsHttpHandler(handler);
            socketsHandler.ConnectCallback = (context, token) =>
            {
                var throwOnWriteStream = new DelegateDelegatingStream(Stream.Null);
                throwOnWriteStream.WriteAsyncMemoryFunc = (buffer, token) => ValueTask.FromException(new IOException(ExceptionMessage));
                throwOnWriteStream.DisposeFunc = (_) => { disposeCalled = true; };
                throwOnWriteStream.DisposeAsyncFunc = () => { disposeCalled = true; return default; };
                return ValueTask.FromResult<Stream>(throwOnWriteStream);
            };

            using HttpClient client = CreateHttpClient(handler);
            client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact;

            HttpRequestException hre = await Assert.ThrowsAnyAsync<HttpRequestException>(async () => await client.GetStringAsync($"{(useSsl ? "https" : "http")}://nowhere.invalid/foo"));

            Debug.Assert(disposeCalled);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task ConnectCallback_ExceptionDuringCallback_ThrowsHttpRequestExceptionWithInnerException(bool useSsl)
        {
            if (useSsl && !PlatformDetection.IsTlsSupported)
            {
                // TLS is not supported on this platform
                return;
            }

            Exception e = new Exception("hello!");

            using HttpClientHandler handler = CreateHttpClientHandler(allowAllCertificates: useSsl);
            var socketsHandler = (SocketsHttpHandler)GetUnderlyingSocketsHttpHandler(handler);
            socketsHandler.ConnectCallback = (context, token) =>
            {
                throw e;
            };

            using HttpClient client = CreateHttpClient(handler);
            client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact;

            HttpRequestException hre = await Assert.ThrowsAnyAsync<HttpRequestException>(async () => await client.GetAsync($"{(useSsl ? "https" : "http")}://nowhere.invalid/foo"));
            Assert.Equal(e, hre.InnerException);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task ConnectCallback_ReturnsNull_ThrowsHttpRequestException(bool useSsl)
        {
            if (useSsl && !PlatformDetection.IsTlsSupported)
            {
                // TLS is not supported on this platform
                return;
            }

            using HttpClientHandler handler = CreateHttpClientHandler(allowAllCertificates: useSsl);
            var socketsHandler = (SocketsHttpHandler)GetUnderlyingSocketsHttpHandler(handler);
            socketsHandler.ConnectCallback = (context, token) =>
            {
                return ValueTask.FromResult<Stream>(null);
            };

            using HttpClient client = CreateHttpClient(handler);
            client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact;

            HttpRequestException hre = await Assert.ThrowsAnyAsync<HttpRequestException>(async () => await client.GetAsync($"{(useSsl ? "https" : "http")}://nowhere.invalid/foo"));
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsTlsSupported))]
        [InlineData(true)]
        [InlineData(false)]
        public async Task ConnectCallback_SslStream_OK(bool useSslStream)
        {
            await LoopbackServerFactory.CreateClientAndServerAsync(
                async uri =>
                {
                    string[] parts = uri.Authority.Split(':', 2);
                    HttpClientHandler handler = CreateHttpClientHandler(allowAllCertificates: true);
                    var socketsHandler = (SocketsHttpHandler)GetUnderlyingSocketsHttpHandler(handler);
                    socketsHandler.ConnectCallback = async (context, token) =>
                    {
                        TcpClient client = new TcpClient();
                        await client.ConnectAsync(parts[0], Int32.Parse(parts[1]));
                        if (useSslStream)
                        {
                            SslClientAuthenticationOptions options = new SslClientAuthenticationOptions();
                            options.RemoteCertificateValidationCallback = (a, b, c, d) => true;
                            options.TargetHost = parts[0];
                            if (context.InitialRequestMessage.Version.Major == 2 && PlatformDetection.SupportsAlpn)
                            {
                                options.ApplicationProtocols = new List<SslApplicationProtocol> { SslApplicationProtocol.Http2 };
                            }
                            var sslStream = new SslStream(client.GetStream());
                            await sslStream.AuthenticateAsClientAsync(options);
                            return sslStream;
                        }
                        else
                        {
                            return client.GetStream();
                        }
                    };
                    using (HttpClient client = CreateHttpClient(handler))
                    {
                        HttpRequestMessage request = CreateRequest(HttpMethod.Get, uri, UseVersion);
                        HttpResponseMessage response = await client.SendAsync(request);
                        if (PlatformDetection.SupportsAlpn)
                        {
                            Assert.Equal(request.Version, response.Version);
                        }
                    }
                },
                async server =>
                {
                    HttpRequestData requestData = await server.HandleRequestAsync();
                }, options: new GenericLoopbackOptions { UseSsl = true });
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsTlsSupported))]
        public async Task ConnectCallback_DerivedSslStream_OK()
        {
            await LoopbackServerFactory.CreateClientAndServerAsync(
                async uri =>
                {
                    string[] parts = uri.Authority.Split(':', 2);
                    HttpClientHandler handler = CreateHttpClientHandler();
                    handler.ServerCertificateCustomValidationCallback = (a, b, c, d) => false;
                    var socketsHandler = (SocketsHttpHandler)GetUnderlyingSocketsHttpHandler(handler);
                    socketsHandler.ConnectCallback = async (context, token) =>
                    {
                        TcpClient client = new TcpClient();
                        await client.ConnectAsync(parts[0], Int32.Parse(parts[1]));

                        SslClientAuthenticationOptions options = new SslClientAuthenticationOptions();
                        options.RemoteCertificateValidationCallback = (a, b, c, d) => true;
                        options.TargetHost = parts[0];
                        if (context.InitialRequestMessage.Version.Major == 2 && PlatformDetection.SupportsAlpn)
                        {
                            options.ApplicationProtocols = new List<SslApplicationProtocol> { SslApplicationProtocol.Http2 };
                        }

                        MySsl myStream = new MySsl(client.GetStream());
                        await myStream.AuthenticateAsClientAsync(options);
                        return myStream;

                    };
                    using (HttpClient client = CreateHttpClient(handler))
                    {
                        HttpRequestMessage request = CreateRequest(HttpMethod.Get, uri, UseVersion);
                        HttpResponseMessage response = await client.SendAsync(request);
                        if (PlatformDetection.SupportsAlpn)
                        {
                            Assert.Equal(request.Version, response.Version);
                        }
                    }
                },
                async server =>
                {
                    HttpRequestData requestData = await server.HandleRequestAsync();
                }, options: new GenericLoopbackOptions { UseSsl = true });
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsTlsSupported))]
        public async Task ConnectCallback_NoAlpn_OK()
        {
            // Create HTTP 1.1 loopback. Http2 should downgrade
            await LoopbackServer.CreateClientAndServerAsync(
                async uri =>
                {
                    string[] parts = uri.Authority.Split(':', 2);

                    HttpClientHandler handler = CreateHttpClientHandler();
                    handler.ServerCertificateCustomValidationCallback = (a, b, c, d) => false;
                    var socketsHandler = (SocketsHttpHandler)GetUnderlyingSocketsHttpHandler(handler);
                    socketsHandler.ConnectCallback = async (context, token) =>
                    {
                        TcpClient client = new TcpClient();
                        await client.ConnectAsync(parts[0], Int32.Parse(parts[1]));

                        SslClientAuthenticationOptions options = new SslClientAuthenticationOptions();
                        options.RemoteCertificateValidationCallback = (a, b, c, d) => true;
                        options.TargetHost = parts[0];

                        SslStream myStream = new SslStream(client.GetStream());
                        await myStream.AuthenticateAsClientAsync(options);
                        return myStream;

                    };
                    using (HttpClient client = CreateHttpClient(handler))
                    {
                        HttpRequestMessage request = CreateRequest(HttpMethod.Get, uri, UseVersion);
                        HttpResponseMessage response = await client.SendAsync(request);
                        Assert.Equal(1, response.Version.Major);
                    }
                },
                async server =>
                {
                    HttpRequestData requestData = await server.HandleRequestAsync();
                }, options: new LoopbackServer.Options { UseSsl = true });
        }

        [Fact]
        public async Task ConnectCallback_MultipleRequests_EachRequestIsUsedOnce()
        {
            using HttpClientHandler handler = CreateHttpClientHandler();
            using HttpClient client = CreateHttpClient(handler);

            handler.MaxConnectionsPerServer = 2;

            TaskCompletionSource connectCallbackEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource connectCallback1Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource connectCallback2Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);

            // Without TLS support the requests would fail before the ConnectCallback runs.
            var uri = new Uri(PlatformDetection.IsTlsSupported ? "https://example.com" : "http://example.com");
            HttpRequestMessage request1 = CreateRequest(HttpMethod.Get, uri, UseVersion, exactVersion: true);
            HttpRequestMessage request2 = CreateRequest(HttpMethod.Get, uri, UseVersion, exactVersion: true);
            HttpRequestMessage request3 = CreateRequest(HttpMethod.Get, uri, UseVersion, exactVersion: true);

            List<int> requestsSeen = new();

            GetUnderlyingSocketsHttpHandler(handler).ConnectCallback = async (context, cancellation) =>
            {
                if (context.InitialRequestMessage == request1) requestsSeen.Add(1);
                else if (context.InitialRequestMessage == request2) requestsSeen.Add(2);
                else if (context.InitialRequestMessage == request3) requestsSeen.Add(3);
                else requestsSeen.Add(-1);

                connectCallbackEntered.SetResult();

                if (context.InitialRequestMessage == request1) await connectCallback1Gate.Task.WaitAsync(TestHelper.PassingTestTimeout);
                if (context.InitialRequestMessage == request2) await connectCallback2Gate.Task.WaitAsync(TestHelper.PassingTestTimeout);

                throw new Exception("No connection");
            };

            Task requestTask1 = client.SendAsync(request1);
            await connectCallbackEntered.Task.WaitAsync(TestHelper.PassingTestTimeout);
            Assert.Equal(new[] { 1 }, requestsSeen);

            connectCallbackEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            Task requestTask2, requestTask3;

            if (UseVersion.Major == 1)
            {
                requestTask2 = client.SendAsync(request2);
                await connectCallbackEntered.Task.WaitAsync(TestHelper.PassingTestTimeout);
                Assert.Equal(new[] { 1, 2 }, requestsSeen);

                connectCallbackEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

                requestTask3 = client.SendAsync(request3);
                await Task.Delay(1);
                Assert.Equal(new[] { 1, 2 }, requestsSeen);

                connectCallback2Gate.SetResult();
                await connectCallbackEntered.Task.WaitAsync(TestHelper.PassingTestTimeout);
                Assert.Equal(new[] { 1, 2, 3 }, requestsSeen);

                // First request was not canceled when the second connection attempt failed
                Assert.NotEqual(TaskStatus.Faulted, requestTask1.Status);

                connectCallback1Gate.SetResult();
            }
            else if (UseVersion.Major == 2)
            {
                requestTask2 = client.SendAsync(request2);
                await Task.Delay(1);
                Assert.Equal(new[] { 1 }, requestsSeen);

                requestTask3 = client.SendAsync(request3);
                await Task.Delay(1);
                Assert.Equal(new[] { 1 }, requestsSeen);

                connectCallback1Gate.SetResult();
                await connectCallbackEntered.Task.WaitAsync(TestHelper.PassingTestTimeout);
                Assert.Equal(new[] { 1, 2 }, requestsSeen);

                connectCallbackEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

                connectCallback2Gate.SetResult();
                await connectCallbackEntered.Task.WaitAsync(TestHelper.PassingTestTimeout);
                Assert.Equal(new[] { 1, 2, 3 }, requestsSeen);
            }
            else
            {
                throw new UnreachableException(UseVersion.ToString());
            }

            await Assert.ThrowsAsync<HttpRequestException>(() => requestTask1).WaitAsync(TestHelper.PassingTestTimeout);
            await Assert.ThrowsAsync<HttpRequestException>(() => requestTask2).WaitAsync(TestHelper.PassingTestTimeout);
            await Assert.ThrowsAsync<HttpRequestException>(() => requestTask3).WaitAsync(TestHelper.PassingTestTimeout);

            Assert.Equal(new[] { 1, 2, 3 }, requestsSeen);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        [SkipOnPlatform(TestPlatforms.Wasi, "System.IO.Pipes is not supported on WASI")]
        public async Task ConnectCallback_UseNamedPipe_Success(bool useSsl)
        {
            if (useSsl && !PlatformDetection.IsTlsSupported)
            {
                // TLS is not supported on this platform
                return;
            }

            string guid = $"{Guid.NewGuid():N}";

            Task clientTask = Task.Run(async () =>
            {
                await using NamedPipeClientStream clientStream = new(".", pipeName: guid, PipeDirection.InOut, PipeOptions.WriteThrough | PipeOptions.Asynchronous, TokenImpersonationLevel.Anonymous);
                await clientStream.ConnectAsync(TestHelper.PassingTestTimeoutMilliseconds);

                using HttpClientHandler handler = CreateHttpClientHandler(UseVersion);
                using HttpClient client = CreateHttpClient(handler);
                client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact;

                GetUnderlyingSocketsHttpHandler(handler).ConnectCallback = (_, _) => new ValueTask<Stream>(clientStream);

                string url = $"{(useSsl ? "https" : "http")}://{guid}/foo";
                Assert.Equal("foo", await client.GetStringAsync(url).WaitAsync(TestHelper.PassingTestTimeoutMilliseconds));
            });

            Task serverTask = Task.Run(async () =>
            {
                await using NamedPipeServerStream serverStream = new(pipeName: guid, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.WriteThrough | PipeOptions.Asynchronous);
                await serverStream.WaitForConnectionAsync().WaitAsync(TestHelper.PassingTestTimeoutMilliseconds);

                // HTTP/1.1 doesn't work over named pipes when going through SslStream as it runs into a deadlock while performing the handshake.
                // The client is trying to write the request headers while the server is trying to write the end of its handshake.
                // As neither side is reading, the writes never complete.
                // We workaround that in tests by always having a pending read on the connection.
                await using Stream serverStreamWrapper = useSsl && UseVersion.Major == 1
                    ? new ReadAheadStream(serverStream, _output)
                    : serverStream;

                var options = new GenericLoopbackOptions { UseSsl = useSsl };
                await using GenericLoopbackConnection connection = await LoopbackServerFactory.CreateConnectionAsync(socket: null, serverStreamWrapper, options);
                await connection.InitializeConnectionAsync();

                HttpRequestData requestData = await connection.HandleRequestAsync(content: "foo").WaitAsync(TestHelper.PassingTestTimeoutMilliseconds);
                Assert.Equal("/foo", requestData.Path);
            });

            await TestHelper.WhenAllCompletedOrAnyFailedWithTimeout(GenericLoopbackServer.LoopbackServerTimeoutMilliseconds, clientTask, serverTask);
        }

        private sealed class ReadAheadStream : DelegatingStream
        {
            private readonly ITestOutputHelper _output;
            private readonly IO.Pipelines.Pipe _pipe;
            private readonly Stream _pipeReaderStream;

            public ReadAheadStream(Stream innerStream, ITestOutputHelper output) : base(innerStream)
            {
                _output = output;

                _pipe = new IO.Pipelines.Pipe();
                _pipeReaderStream = _pipe.Reader.AsStream();

                _ = Task.Run(async () =>
                {
                    try
                    {
                        await IO.Pipelines.StreamPipeExtensions.CopyToAsync(innerStream, _pipe.Writer);
                    }
                    catch (Exception ex)
                    {
                        _output.WriteLine($"ReadAheadStream ignored exception: {ex}");
                    }
                });
            }

            public override bool CanSeek => false;

            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
                _pipeReaderStream.ReadAsync(buffer, offset, count, cancellationToken);

            public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
                _pipeReaderStream.ReadAsync(buffer, cancellationToken);

            public override int Read(byte[] buffer, int offset, int count) =>
                _pipeReaderStream.Read(buffer, offset, count);

            public override int Read(Span<byte> buffer) =>
                _pipeReaderStream.Read(buffer);

            public override int ReadByte() =>
                _pipeReaderStream.ReadByte();
        }
    }

    [SkipOnPlatform(TestPlatforms.Browser, "Socket is not supported on Browser")]
    public sealed class SocketsHttpHandlerTest_ConnectCallback_Http11 : SocketsHttpHandlerTest_ConnectCallback
    {
        public SocketsHttpHandlerTest_ConnectCallback_Http11(ITestOutputHelper output) : base(output) { }
    }

    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.SupportsAlpn))]
    public sealed class SocketsHttpHandlerTest_ConnectCallback_Http2 : SocketsHttpHandlerTest_ConnectCallback
    {
        public SocketsHttpHandlerTest_ConnectCallback_Http2(ITestOutputHelper output) : base(output) { }
        protected override Version UseVersion => HttpVersion.Version20;

        [Fact]
        public async Task Http2Connection_DroppedWhenDowngradingToHttp11WhenAtMaxConnections()
        {
            // Regression test for https://github.com/dotnet/runtime/issues/99401
            await LoopbackServer.CreateClientAndServerAsync(
                async uri =>
                {
                    using HttpClientHandler handler = CreateHttpClientHandler();
                    using HttpClient client = CreateHttpClient(handler);

                    int connectionCount = 0;

                    GetUnderlyingSocketsHttpHandler(handler).MaxConnectionsPerServer = 1;

                    GetUnderlyingSocketsHttpHandler(handler).ConnectCallback = async (context, token) =>
                    {
                        connectionCount++;

                        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                        await socket.ConnectAsync(context.DnsEndPoint, token);
                        var stream = new NetworkStream(socket, ownsSocket: true);

                        // Not using ALPN, so the client will attempt to downgrade to HTTP/1.1.
                        var options = new SslClientAuthenticationOptions();
                        options.RemoteCertificateValidationCallback = (_, _, _, _) => true;
                        options.TargetHost = context.DnsEndPoint.Host;

                        var sslStream = new SslStream(stream);
                        await sslStream.AuthenticateAsClientAsync(options);
                        return sslStream;
                    };

                    // Send a request to establish the first HTTP/1.1 connection.
                    using HttpResponseMessage response1 = await client.SendAsync(CreateRequest(HttpMethod.Get, uri, HttpVersion.Version11));
                    Assert.Equal(1, connectionCount);
                    Assert.Equal("1", await response1.Content.ReadAsStringAsync());

                    // Send an HTTP/2 request that will be downgraded to HTTP/1.1.
                    // The new connection should be thrown away as we're at the connection limit,
                    // and the request should be handled using the existing HTTP/1.1 connection.
                    using HttpResponseMessage response2 = await client.SendAsync(CreateRequest(HttpMethod.Get, uri, HttpVersion.Version20));
                    Assert.Equal(2, connectionCount);
                    Assert.Equal("2", await response2.Content.ReadAsStringAsync());

                    // If we now block the first connection, the second request should wait without attempting to open a new connection.
                    Task<string> firstRequestTask = client.GetStringAsync(uri);
                    Task<string> secondRequestTask = client.GetStringAsync(uri);

                    Assert.Equal("3", await firstRequestTask);
                    Assert.Equal("4", await secondRequestTask);

                    Assert.Equal(2, connectionCount);
                },
                async server =>
                {
                    await using LoopbackServer.Connection connection = await server.EstablishConnectionAsync();

                    await connection.ReadRequestHeaderAndSendResponseAsync(content: "1");

                    // The client should throw away this connection as soon as it notices there's no ALPN for HTTP/2.
                    await using var secondConnection = await server.EstablishConnectionAsync();
                    await Assert.ThrowsAnyAsync<Exception>(() => secondConnection.ReadRequestDataAsync());

                    await connection.ReadRequestHeaderAndSendResponseAsync(content: "2");
                    await connection.ReadRequestHeaderAndSendResponseAsync(content: "3");
                    await connection.ReadRequestHeaderAndSendResponseAsync(content: "4");
                },
                new LoopbackServer.Options { UseSsl = true });
        }
    }

    public abstract class SocketsHttpHandler_ConnectionPoolPartitioning_Test : HttpClientHandlerTestBase
    {
        public SocketsHttpHandler_ConnectionPoolPartitioning_Test(ITestOutputHelper output) : base(output) { }

        private string AuthorityHeaderName => UseVersion == HttpVersion.Version11 ? "Host" : ":authority";

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task DoNotPartitionConnectionPoolBySni_SharesConnectionAcrossSslHostNames(bool doNotPartitionBySni)
        {
            var sniValues = new List<string>();
            var options = new GenericLoopbackOptions { UseSsl = true };

            await LoopbackServerFactory.CreateClientAndServerAsync(
                async uri =>
                {
                    using HttpClientHandler handler = CreateHttpClientHandler();
                    ConfigureSniCallback(handler, sniValues);

                    using HttpClient client = CreateHttpClient(handler);

                    // Both requests target the same URI (same scheme/host/port) but set a different Host header,
                    // which by default partitions the connection pool by the Host header (used as SNI / SslHostName).
                    HttpRequestMessage request1 = CreateRequest(HttpMethod.Get, uri, UseVersion, exactVersion: true);
                    request1.Headers.Host = "host1.test";

                    HttpRequestMessage request2 = CreateRequest(HttpMethod.Get, uri, UseVersion, exactVersion: true);
                    request2.Headers.Host = "host2.test";

                    if (doNotPartitionBySni)
                    {
                        ExperimentalDangerousDoNotPartitionConnectionPoolBySni(request1);
                        ExperimentalDangerousDoNotPartitionConnectionPoolBySni(request2);
                    }

                    using (HttpResponseMessage response1 = await client.SendAsync(request1))
                    {
                        Assert.Equal(HttpStatusCode.OK, response1.StatusCode);
                    }

                    using (HttpResponseMessage response2 = await client.SendAsync(request2))
                    {
                        Assert.Equal(HttpStatusCode.OK, response2.StatusCode);
                    }

                    if (doNotPartitionBySni)
                    {
                        // A single TLS handshake should have occurred and been reused for both requests.
                        Assert.Equal(new[] { "host1.test" }, sniValues);
                    }
                    else
                    {
                        // Each request established its own TLS session with its own SNI value.
                        Assert.Equal(new[] { "host1.test", "host2.test" }, sniValues);
                    }
                },
                async server =>
                {
                    if (server is Http2LoopbackServer http2Server)
                    {
                        http2Server.AllowMultipleConnections = true;
                    }

                    await using GenericLoopbackConnection connection1 = await server.EstablishGenericConnectionAsync();
                    HttpRequestData firstRequest = await connection1.ReadRequestDataAsync(readBody: false);
                    await connection1.SendResponseAsync();

                    Assert.Equal("host1.test", firstRequest.GetSingleHeaderValue(AuthorityHeaderName));

                    if (doNotPartitionBySni)
                    {
                        // Second request should reuse the existing connection because partitioning by SNI is disabled.
                        HttpRequestData secondRequest = await connection1.ReadRequestDataAsync(readBody: false);
                        await connection1.SendResponseAsync();
                        Assert.Equal("host2.test", secondRequest.GetSingleHeaderValue(AuthorityHeaderName));
                    }
                    else
                    {
                        // Without the opt-in, the second request goes to a separate pool and opens a new connection.
                        await using GenericLoopbackConnection connection2 = await server.EstablishGenericConnectionAsync();
                        HttpRequestData secondRequest = await connection2.ReadRequestDataAsync(readBody: false);
                        await connection2.SendResponseAsync();
                        Assert.Equal("host2.test", secondRequest.GetSingleHeaderValue(AuthorityHeaderName));
                    }
                },
                options: options);
        }

        [Fact]
        public async Task DoNotPartitionConnectionPoolBySni_DoesNotShareConnectionWithRequestsThatDidNotOptIn()
        {
            // A request opted into the unpartitioned pool (sslHostName = null) and a request that did not opt in
            // (sslHostName = "host1.test") have different connection pool keys even for the same host, so they
            // must not share a connection.
            var sniValues = new List<string>();
            var options = new GenericLoopbackOptions { UseSsl = true };

            await LoopbackServerFactory.CreateClientAndServerAsync(
                async uri =>
                {
                    using HttpClientHandler handler = CreateHttpClientHandler();
                    ConfigureSniCallback(handler, sniValues);

                    using HttpClient client = CreateHttpClient(handler);

                    HttpRequestMessage request1 = CreateRequest(HttpMethod.Get, uri, UseVersion, exactVersion: true);
                    request1.Headers.Host = "host1.test";
                    ExperimentalDangerousDoNotPartitionConnectionPoolBySni(request1);

                    HttpRequestMessage request2 = CreateRequest(HttpMethod.Get, uri, UseVersion, exactVersion: true);
                    request2.Headers.Host = "host1.test";

                    using (HttpResponseMessage response1 = await client.SendAsync(request1))
                    {
                        Assert.Equal(HttpStatusCode.OK, response1.StatusCode);
                    }

                    using (HttpResponseMessage response2 = await client.SendAsync(request2))
                    {
                        Assert.Equal(HttpStatusCode.OK, response2.StatusCode);
                    }

                    // Two separate TLS handshakes were performed - one per connection.
                    Assert.Equal(new[] { "host1.test", "host1.test" }, sniValues);
                },
                async server =>
                {
                    if (server is Http2LoopbackServer http2Server)
                    {
                        http2Server.AllowMultipleConnections = true;
                    }

                    await using GenericLoopbackConnection connection1 = await server.EstablishGenericConnectionAsync();
                    HttpRequestData firstRequest = await connection1.ReadRequestDataAsync(readBody: false);
                    await connection1.SendResponseAsync();
                    Assert.Equal("host1.test", firstRequest.GetSingleHeaderValue(AuthorityHeaderName));

                    await using GenericLoopbackConnection connection2 = await server.EstablishGenericConnectionAsync();
                    HttpRequestData secondRequest = await connection2.ReadRequestDataAsync(readBody: false);
                    await connection2.SendResponseAsync();
                    Assert.Equal("host1.test", secondRequest.GetSingleHeaderValue(AuthorityHeaderName));
                },
                options: options);
        }

        private static void ConfigureSniCallback(HttpClientHandler handler, List<string> sniValues)
        {
            SslClientAuthenticationOptions sslOptions = GetUnderlyingSocketsHttpHandler(handler).SslOptions;
            // Disable TLS session resumption so that cert validation callback fires for every handshake.
            sslOptions.AllowTlsResume = false;
            sslOptions.RemoteCertificateValidationCallback = (sender, _, _, _) =>
            {
                string sni = sender switch
                {
                    SslStream s => s.TargetHostName,
                    QuicConnection q => q.TargetHostName,
                    _ => null
                };
                sniValues.Add(sni);
                return true;
            };
        }

        [UnsafeAccessor(UnsafeAccessorKind.Method)]
        private static extern void ExperimentalDangerousDoNotPartitionConnectionPoolBySni(HttpRequestMessage request);
    }

    // These tests partition by SNI, so they need TLS (which also implies SocketsHttpHandler is supported).
    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.IsTlsSupported))]
    public sealed class SocketsHttpHandler_ConnectionPoolPartitioning_Http11_Test : SocketsHttpHandler_ConnectionPoolPartitioning_Test
    {
        public SocketsHttpHandler_ConnectionPoolPartitioning_Http11_Test(ITestOutputHelper output) : base(output) { }
        protected override Version UseVersion => HttpVersion.Version11;
    }

    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.SupportsAlpn))]
    public sealed class SocketsHttpHandler_ConnectionPoolPartitioning_Http2_Test : SocketsHttpHandler_ConnectionPoolPartitioning_Test
    {
        public SocketsHttpHandler_ConnectionPoolPartitioning_Http2_Test(ITestOutputHelper output) : base(output) { }
        protected override Version UseVersion => HttpVersion.Version20;
    }

    [ConditionalClass(typeof(HttpClientHandlerTestBase), nameof(IsHttp3Supported))]
    public sealed class SocketsHttpHandler_ConnectionPoolPartitioning_Http3_Test : SocketsHttpHandler_ConnectionPoolPartitioning_Test
    {
        public SocketsHttpHandler_ConnectionPoolPartitioning_Http3_Test(ITestOutputHelper output) : base(output) { }
        protected override Version UseVersion => HttpVersion.Version30;
    }

    public abstract class SocketsHttpHandlerTest_PlaintextStreamFilter : HttpClientHandlerTestBase
    {
        public SocketsHttpHandlerTest_PlaintextStreamFilter(ITestOutputHelper output) : base(output) { }

        public static IEnumerable<object[]> PlaintextStreamFilter_ContextHasCorrectProperties_Success_MemberData() =>
            from useSsl in new[] { false, true }
            from syncRequest in new[] { false, true }
            from syncCallback in new[] { false, true }
            select new object[] { useSsl, syncRequest, syncCallback };

        [Theory]
        [MemberData(nameof(PlaintextStreamFilter_ContextHasCorrectProperties_Success_MemberData))]
        [SkipOnPlatform(TestPlatforms.Android, "Synchronous Send is not supported on Android")]
        [SkipOnPlatform(TestPlatforms.Wasi, "Synchronous socket operations are not supported on WASI")]
        public async Task PlaintextStreamFilter_ContextHasCorrectProperties_Success(bool useSsl, bool syncRequest, bool syncCallback)
        {
            if (useSsl && !PlatformDetection.IsTlsSupported)
            {
                // TLS is not supported on this platform
                return;
            }

            if (syncRequest && UseVersion > HttpVersion.Version11)
            {
                // Sync requests are only supported on 1.x
                return;
            }

            GenericLoopbackOptions options = new GenericLoopbackOptions() { UseSsl = useSsl };
            await LoopbackServerFactory.CreateClientAndServerAsync(
                async uri =>
                {
                    HttpRequestMessage requestMessage = new HttpRequestMessage(HttpMethod.Get, uri);
                    requestMessage.Version = UseVersion;
                    requestMessage.VersionPolicy = HttpVersionPolicy.RequestVersionExact;

                    using HttpClientHandler handler = CreateHttpClientHandler(allowAllCertificates: true);
                    var socketsHandler = (SocketsHttpHandler)GetUnderlyingSocketsHttpHandler(handler);

                    long connectCallbackConnectionId = -1;
                    socketsHandler.ConnectCallback = (context, token) =>
                    {
                        connectCallbackConnectionId = context.ConnectionId;
                        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                        socket.Connect(context.DnsEndPoint);
                        return ValueTask.FromResult<Stream>(new NetworkStream(socket, ownsSocket: true));
                    };

                    socketsHandler.PlaintextStreamFilter = async (context, token) =>
                    {
                        Assert.Equal(UseVersion, context.NegotiatedHttpVersion);
                        Assert.Equal(requestMessage, context.InitialRequestMessage);
                        // The filter observes the same connection id surfaced to the ConnectCallback.
                        Assert.Equal(connectCallbackConnectionId, context.ConnectionId);

                        if (!syncCallback)
                        {
                            await Task.Delay(1); // to increase the chances of the whole operation completing asynchronously, without consuming too much additional time
                        }

                        return context.PlaintextStream;
                    };

                    using HttpClient client = CreateHttpClient(handler);

                    HttpResponseMessage response = await (syncRequest ?
                        Task.Run(() => client.Send(requestMessage)) :
                        client.SendAsync(requestMessage));
                    Assert.Equal("foo", await response.Content.ReadAsStringAsync());
                },
                async server =>
                {
                    await server.AcceptConnectionSendResponseAndCloseAsync(content: "foo");
                }, options: options);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task PlaintextStreamFilter_SimpleDelegatingStream_Success(bool useSsl)
        {
            if (useSsl && !PlatformDetection.IsTlsSupported)
            {
                // TLS is not supported on this platform
                return;
            }

            GenericLoopbackOptions options = new GenericLoopbackOptions() { UseSsl = useSsl };
            await LoopbackServerFactory.CreateClientAndServerAsync(
                async uri =>
                {
                    using HttpClientHandler handler = CreateHttpClientHandler(allowAllCertificates: true);
                    var socketsHandler = (SocketsHttpHandler)GetUnderlyingSocketsHttpHandler(handler);
                    socketsHandler.PlaintextStreamFilter = (context, token) =>
                    {
                        Assert.Equal(UseVersion, context.NegotiatedHttpVersion);

                        DelegateStream newStream = new DelegateStream(
                            canReadFunc: () => true,
                            canWriteFunc: () => true,
                            readAsyncFunc: context.PlaintextStream.ReadAsync,
                            writeAsyncFunc: context.PlaintextStream.WriteAsync,
                            disposeFunc: (disposing) => { if (disposing) { context.PlaintextStream.Dispose(); } });

                        return ValueTask.FromResult<Stream>(newStream);
                    };

                    using HttpClient client = CreateHttpClient(handler);
                    client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact;

                    using HttpResponseMessage response = await client.GetAsync(uri);
                    Assert.Equal("foo", await response.Content.ReadAsStringAsync());
                },
                async server =>
                {
                    HttpRequestData request = await server.AcceptConnectionSendResponseAndCloseAsync(content: "foo");
                    if (request.Version == HttpVersion20.Value)
                    {
                        HttpHeaderData schemeHeader = Assert.Single(request.Headers, headerData => headerData.Name == ":scheme");
                        Assert.Equal(useSsl ? "https" : "http", schemeHeader.Value);
                    }
                }, options: options);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsTlsSupported))]
        public async Task PlaintextStreamFilter_HttpsProxyTunnel_RunsPerHopWithDistinctConnectionIds()
        {
            if (UseVersion == HttpVersion.Version30)
            {
                return; // HTTP/3 (QUIC) cannot be tunneled through an HTTP CONNECT proxy.
            }

            var invocations = new List<(Version Version, long ConnectionId)>();

            using LoopbackProxyServer proxyServer = LoopbackProxyServer.Create();

            using HttpClientHandler handler = CreateHttpClientHandler(allowAllCertificates: true);
            var socketsHandler = (SocketsHttpHandler)GetUnderlyingSocketsHttpHandler(handler);
            handler.Proxy = new WebProxy(proxyServer.Uri);
            socketsHandler.PlaintextStreamFilter = (context, token) =>
            {
                lock (invocations)
                {
                    invocations.Add((context.NegotiatedHttpVersion, context.ConnectionId));
                }
                return ValueTask.FromResult(context.PlaintextStream);
            };

            using HttpClient client = CreateHttpClient(handler);

            await LoopbackServerFactory.CreateClientAndServerAsync(
                async uri =>
                {
                    using HttpRequestMessage request = CreateRequest(HttpMethod.Get, uri, UseVersion, exactVersion: true);
                    using HttpResponseMessage response = await client.SendAsync(TestAsync, request);
                    Assert.True(response.IsSuccessStatusCode);

                    // The filter runs once per hop, each hop being a distinct connection: first the HTTP/1.1 CONNECT
                    // connection to the proxy, then the connection negotiated with the origin over the tunnel (e.g.
                    // HTTP/2). Only the latter serves the request, so only its id ends up on the request.
                    Assert.Equal(2, invocations.Count);
                    Assert.Equal(HttpVersion.Version11, invocations[0].Version);
                    Assert.Equal(UseVersion, invocations[1].Version);
                    Assert.NotEqual(invocations[0].ConnectionId, invocations[1].ConnectionId);
                    Assert.NotNull(request.ConnectionId);
                    Assert.Equal(request.ConnectionId.Value, invocations[1].ConnectionId);
                },
                server => server.HandleRequestAsync(),
                // HTTPS origin forces an HTTP/1 CONNECT tunnel through the proxy.
                options: new GenericLoopbackOptions() { UseSsl = true });
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task PlaintextStreamFilter_ConnectionPrefix_Success(bool useSsl)
        {
            if (useSsl && !PlatformDetection.IsTlsSupported)
            {
                // TLS is not supported on this platform
                return;
            }

            byte[] RequestPrefix = "request prefix\r\n"u8.ToArray();
            byte[] ResponsePrefix = "response prefix\r\n"u8.ToArray();

            using var listenSocket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            listenSocket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            listenSocket.Listen();

            Task clientTask = Task.Run(async () =>
            {
                using HttpClientHandler handler = CreateHttpClientHandler(allowAllCertificates: true);
                var socketsHandler = (SocketsHttpHandler)GetUnderlyingSocketsHttpHandler(handler);
                socketsHandler.PlaintextStreamFilter = async (context, token) =>
                {
                    await context.PlaintextStream.WriteAsync(RequestPrefix);

                    byte[] buffer = new byte[ResponsePrefix.Length];
                    await context.PlaintextStream.ReadAsync(buffer);
                    Assert.True(buffer.SequenceEqual(ResponsePrefix));

                    return context.PlaintextStream;
                };

                using HttpClient client = CreateHttpClient(handler);
                client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact;

                string response = await client.GetStringAsync($"{(useSsl ? "https" : "http")}://{listenSocket.LocalEndPoint}/foo");
                Assert.Equal("foo", response);
            });

            Task serverTask = Task.Run(async () =>
            {
                Socket serverSocket = await listenSocket.AcceptAsync();
                Stream serverStream = new NetworkStream(serverSocket, ownsSocket: true);

                if (useSsl)
                {
                    var sslStream = new SslStream(serverStream, false, delegate { return true; });

                    using (X509Certificate2 cert = System.Net.Test.Common.Configuration.Certificates.GetServerCertificate())
                    {
                        SslServerAuthenticationOptions options = new SslServerAuthenticationOptions();

                        options.EnabledSslProtocols = SslProtocols.Tls12;

                        var protocols = new List<SslApplicationProtocol>();
                        protocols.Add(SslApplicationProtocol.Http2);
                        options.ApplicationProtocols = protocols;

                        options.ServerCertificate = cert;

                        await sslStream.AuthenticateAsServerAsync(options, CancellationToken.None).ConfigureAwait(false);
                    }

                    serverStream = sslStream;
                }

                byte[] buffer = new byte[RequestPrefix.Length];
                await serverStream.ReadAsync(buffer);
                Assert.True(buffer.SequenceEqual(RequestPrefix));

                await serverStream.WriteAsync(ResponsePrefix);

                await using GenericLoopbackConnection loopbackConnection = await LoopbackServerFactory.CreateConnectionAsync(socket: null, serverStream, new GenericLoopbackOptions() { UseSsl = false });
                await loopbackConnection.InitializeConnectionAsync();

                HttpRequestData requestData = await loopbackConnection.ReadRequestDataAsync();
                Assert.Equal("/foo", requestData.Path);

                await loopbackConnection.SendResponseAsync(content: "foo");
            });

            await new Task[] { clientTask, serverTask }.WhenAllOrAnyFailed();
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task PlaintextStreamFilter_ExceptionDuringCallback_ThrowsHttpRequestExceptionWithInnerException(bool useSsl)
        {
            if (useSsl && !PlatformDetection.IsTlsSupported)
            {
                // TLS is not supported on this platform
                return;
            }

            Exception e = new Exception("hello!");

            GenericLoopbackOptions options = new GenericLoopbackOptions() { UseSsl = useSsl };
            await LoopbackServerFactory.CreateClientAndServerAsync(
                async uri =>
                {
                    HttpRequestMessage requestMessage = new HttpRequestMessage(HttpMethod.Get, uri);
                    requestMessage.Version = UseVersion;
                    requestMessage.VersionPolicy = HttpVersionPolicy.RequestVersionExact;

                    using HttpClientHandler handler = CreateHttpClientHandler(allowAllCertificates: true);
                    var socketsHandler = (SocketsHttpHandler)GetUnderlyingSocketsHttpHandler(handler);
                    socketsHandler.PlaintextStreamFilter = (context, token) =>
                    {
                        throw e;
                    };

                    using HttpClient client = CreateHttpClient(handler);

                    HttpRequestException hre = await Assert.ThrowsAnyAsync<HttpRequestException>(async () => await client.SendAsync(requestMessage));
                    Assert.Equal(e, hre.InnerException);
                },
                async server =>
                {
                    await IgnoreExceptions(server.AcceptConnectionSendResponseAndCloseAsync(content: "foo"));
                }, options: options);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task PlaintextStreamFilter_ReturnsNull_ThrowsHttpRequestException(bool useSsl)
        {
            if (useSsl && !PlatformDetection.IsTlsSupported)
            {
                // TLS is not supported on this platform
                return;
            }

            GenericLoopbackOptions options = new GenericLoopbackOptions() { UseSsl = useSsl };
            await LoopbackServerFactory.CreateClientAndServerAsync(
                async uri =>
                {
                    HttpRequestMessage requestMessage = new HttpRequestMessage(HttpMethod.Get, uri);
                    requestMessage.Version = UseVersion;
                    requestMessage.VersionPolicy = HttpVersionPolicy.RequestVersionExact;

                    using HttpClientHandler handler = CreateHttpClientHandler(allowAllCertificates: true);
                    var socketsHandler = (SocketsHttpHandler)GetUnderlyingSocketsHttpHandler(handler);
                    socketsHandler.PlaintextStreamFilter = (context, token) =>
                    {
                        return ValueTask.FromResult<Stream>(null);
                    };

                    using HttpClient client = CreateHttpClient(handler);

                    HttpRequestException hre = await Assert.ThrowsAnyAsync<HttpRequestException>(async () => await client.SendAsync(requestMessage));
                },
                async server =>
                {
                    await IgnoreExceptions(server.AcceptConnectionSendResponseAndCloseAsync(content: "foo"));
                }, options: options);
        }
    }

    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.IsNotBrowser))]
    public sealed class SocketsHttpHandlerTest_PlaintextStreamFilter_Http11 : SocketsHttpHandlerTest_PlaintextStreamFilter
    {
        public SocketsHttpHandlerTest_PlaintextStreamFilter_Http11(ITestOutputHelper output) : base(output) { }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task PlaintextStreamFilter_CustomStream_Success(bool useSsl)
        {
            if (useSsl && !PlatformDetection.IsTlsSupported)
            {
                // TLS is not supported on this platform
                return;
            }

            GenericLoopbackOptions options = new GenericLoopbackOptions() { UseSsl = useSsl };
            await LoopbackServerFactory.CreateClientAndServerAsync(
                async uri =>
                {
                    using HttpClientHandler handler = CreateHttpClientHandler(allowAllCertificates: true);
                    var socketsHandler = (SocketsHttpHandler)GetUnderlyingSocketsHttpHandler(handler);
                    socketsHandler.PlaintextStreamFilter = (context, token) =>
                    {
                        Assert.Equal(UseVersion, context.NegotiatedHttpVersion);

                        context.PlaintextStream.Dispose();

                        MemoryStream memoryStream = new MemoryStream();
                        memoryStream.Write("HTTP/1.1 200 OK\r\nContent-Length: 3\r\n\r\nfoo"u8);
                        memoryStream.Seek(0, SeekOrigin.Begin);

                        DelegateStream newStream = new DelegateStream(
                            canReadFunc: () => true,
                            canWriteFunc: () => true,
                            readAsyncFunc: (buffer, offset, length, cancellationToken) => memoryStream.ReadAsync(buffer, offset, length, cancellationToken),
                            writeAsyncFunc: (buffer, offset, length, cancellationToken) => Task.CompletedTask);

                        return ValueTask.FromResult<Stream>(newStream);
                    };

                    using HttpClient client = CreateHttpClient(handler);

                    HttpResponseMessage response = await client.GetAsync(uri);
                    Assert.Equal("foo", await response.Content.ReadAsStringAsync());
                },
                async server =>
                {
                    // Client intentionally disconnects. Ignore exception.
                    try
                    {
                        await server.AcceptConnectionSendResponseAndCloseAsync(content: "foo");
                    }
                    catch (IOException) { }
                }, options: options);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task PlaintextStreamFilter_Logging_Success(bool useSsl)
        {
            if (useSsl && !PlatformDetection.IsTlsSupported)
            {
                // TLS is not supported on this platform
                return;
            }

            bool log = int.TryParse(Environment.GetEnvironmentVariable("DOTNET_TEST_SOCKETSHTTPHANDLERLOG"), out int value) && value == 1;

            GenericLoopbackOptions options = new GenericLoopbackOptions() { UseSsl = useSsl };
            await LoopbackServerFactory.CreateClientAndServerAsync(
                async uri =>
                {
                    string sendText = "";
                    string recvText = "";

                    using HttpClientHandler handler = CreateHttpClientHandler(allowAllCertificates: true);
                    var socketsHandler = (SocketsHttpHandler)GetUnderlyingSocketsHttpHandler(handler);
                    socketsHandler.PlaintextStreamFilter = (context, token) =>
                    {
                        Assert.Equal(HttpVersion.Version11, context.NegotiatedHttpVersion);

                        static void Log(ref string text, bool log, string prefix, Stream stream, ReadOnlySpan<char> hex, ReadOnlySpan<char> ascii)
                        {
                            if (log) Console.WriteLine($"[{prefix} {stream.GetHashCode():X8}] {hex.ToString().PadRight(71)}  {ascii.ToString()}");
                            text += ascii.ToString();
                        }

                        return ValueTask.FromResult<Stream>(new BytesLoggingStream(
                            context.PlaintextStream,
                            (stream, hex, ascii) => Log(ref sendText, log, "SEND", stream, hex, ascii),
                            (stream, hex, ascii) => Log(ref recvText, log, "RECV", stream, hex, ascii)));
                    };

                    using HttpClient client = CreateHttpClient(handler);
                    using HttpResponseMessage response = await client.GetAsync(uri);
                    Assert.Equal("hello", await response.Content.ReadAsStringAsync());

                    Assert.Contains("GET / HTTP/1.1", sendText);
                    Assert.Contains("Host: ", sendText);

                    Assert.Contains("HTTP/1.1 200 OK", recvText);
                    Assert.Contains("hello", recvText);
                },
                async server =>
                {
                    await server.AcceptConnectionSendResponseAndCloseAsync(content: "hello");
                }, options: options);
        }
    }

    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.SupportsAlpn))]
    public sealed class SocketsHttpHandlerTest_PlaintextStreamFilter_Http2 : SocketsHttpHandlerTest_PlaintextStreamFilter
    {
        public SocketsHttpHandlerTest_PlaintextStreamFilter_Http2(ITestOutputHelper output) : base(output) { }
        protected override Version UseVersion => HttpVersion.Version20;
    }

    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.SupportsAlpn))]
    public sealed class SocketsHttpHandlerTest_Cookies_Http2 : HttpClientHandlerTest_Cookies
    {
        public SocketsHttpHandlerTest_Cookies_Http2(ITestOutputHelper output) : base(output) { }
        protected override Version UseVersion => HttpVersion.Version20;
    }

    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.SupportsAlpn))]
    public sealed class SocketsHttpHandlerTest_HttpClientHandlerTest_Http2 : HttpClientHandlerTest
    {
        public SocketsHttpHandlerTest_HttpClientHandlerTest_Http2(ITestOutputHelper output) : base(output) { }
        protected override Version UseVersion => HttpVersion.Version20;
    }

    public sealed class SocketsHttpHandlerTest_HttpClientHandlerTest_Headers_Http11 : HttpClientHandlerTest_Headers
    {
        public SocketsHttpHandlerTest_HttpClientHandlerTest_Headers_Http11(ITestOutputHelper output) : base(output) { }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsNotNodeJS))]
        [InlineData("foo ", "bar ")]
        [InlineData("foo", " bar")]
        [InlineData("foo", "bar\t")]
        [InlineData("foo", "\tbar")]
        [InlineData("foo ", " bar ")]
        [InlineData("foo", "\tbar\t")]
        [InlineData("foo", "\t bar \t")]
        [InlineData("foo  ", " \t bar  \r\n ")]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/101115", typeof(PlatformDetection), nameof(PlatformDetection.IsFirefox))]
        public async Task ResponseHeaders_ExtraWhitespace_Trimmed(string name, string value)
        {
            await LoopbackServer.CreateClientAndServerAsync(async uri =>
            {
                using HttpClient client = CreateHttpClient();

                using HttpResponseMessage response = await client.GetAsync(uri);

                Assert.True(response.Headers.NonValidated.TryGetValues("foo", out HeaderStringValues values));
                Assert.Equal("bar", Assert.Single(values));
            },
            async server =>
            {
                await server.HandleRequestAsync(headers: new[] { new HttpHeaderData(name, value) });
            });
        }
    }

    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.SupportsAlpn))]
    public sealed class SocketsHttpHandlerTest_HttpClientHandlerTest_Headers_Http2 : HttpClientHandlerTest_Headers
    {
        public SocketsHttpHandlerTest_HttpClientHandlerTest_Headers_Http2(ITestOutputHelper output) : base(output) { }
        protected override Version UseVersion => HttpVersion.Version20;
    }

    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.SupportsAlpn))]
    public sealed class SocketsHttpHandler_HttpClientHandler_Cancellation_Test_Http2 : SocketsHttpHandler_Cancellation_Test
    {
        public SocketsHttpHandler_HttpClientHandler_Cancellation_Test_Http2(ITestOutputHelper output) : base(output) { }
        protected override Version UseVersion => HttpVersion.Version20;
    }

    [ConditionalClass(typeof(HttpClientHandlerTestBase), nameof(IsHttp3Supported))]
    public sealed class SocketsHttpHandlerTest_HttpClientHandlerTest_Http3 : HttpClientHandlerTest
    {
        public SocketsHttpHandlerTest_HttpClientHandlerTest_Http3(ITestOutputHelper output) : base(output) { }
        protected override Version UseVersion => HttpVersion.Version30;
    }

    [ConditionalClass(typeof(HttpClientHandlerTestBase), nameof(IsHttp3Supported))]
    public sealed class SocketsHttpHandlerTest_Cookies_Http3 : HttpClientHandlerTest_Cookies
    {
        public SocketsHttpHandlerTest_Cookies_Http3(ITestOutputHelper output) : base(output) { }
        protected override Version UseVersion => HttpVersion.Version30;
    }

    [ConditionalClass(typeof(HttpClientHandlerTestBase), nameof(IsHttp3Supported))]
    public sealed class SocketsHttpHandlerTest_HttpClientHandlerTest_Headers_Http3 : HttpClientHandlerTest_Headers
    {
        public SocketsHttpHandlerTest_HttpClientHandlerTest_Headers_Http3(ITestOutputHelper output) : base(output) { }
        protected override Version UseVersion => HttpVersion.Version30;
    }

    [ConditionalClass(typeof(HttpClientHandlerTestBase), nameof(IsHttp3Supported))]
    public sealed class SocketsHttpHandler_HttpClientHandler_Cancellation_Test_Http3 : SocketsHttpHandler_Cancellation_Test
    {
        public SocketsHttpHandler_HttpClientHandler_Cancellation_Test_Http3(ITestOutputHelper output) : base(output) { }
        protected override Version UseVersion => HttpVersion.Version30;
    }

    [ConditionalClass(typeof(HttpClientHandlerTestBase), nameof(IsHttp3Supported))]
    public sealed class SocketsHttpHandler_HttpClientHandler_AltSvc_Test_Http3 : HttpClientHandler_AltSvc_Test
    {
        public SocketsHttpHandler_HttpClientHandler_AltSvc_Test_Http3(ITestOutputHelper output) : base(output) { }
        protected override Version UseVersion => HttpVersion.Version30;
    }

    [ConditionalClass(typeof(HttpClientHandlerTestBase), nameof(IsHttp3Supported))]
    public sealed class SocketsHttpHandler_HttpClientHandler_Finalization_Http3 : HttpClientHandler_Finalization_Test
    {
        public SocketsHttpHandler_HttpClientHandler_Finalization_Http3(ITestOutputHelper output) : base(output) { }
        protected override Version UseVersion => HttpVersion.Version30;
    }

    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.IsNotBrowser))]
    public abstract class SocketsHttpHandler_RequestValidationTest
    {
        protected abstract bool TestAsync { get; }

        [Fact]
        public void Send_NullRequest_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>("request", () =>
            {
                var invoker = new HttpMessageInvoker(new SocketsHttpHandler());
                if (TestAsync)
                {
                    invoker.SendAsync(null, CancellationToken.None);
                }
                else
                {
                    invoker.Send(null, CancellationToken.None);
                }
            });
        }

        [Fact]
        public void Send_NullRequestUri_ThrowsInvalidOperationException()
        {
            Throws<InvalidOperationException>(new HttpRequestMessage());
        }

        [Fact]
        public void Send_RelativeRequestUri_ThrowsInvalidOperationException()
        {
            Throws<InvalidOperationException>(new HttpRequestMessage(HttpMethod.Get, new Uri("/relative", UriKind.Relative)));
        }

        [Fact]
        public void Send_UnsupportedRequestUriScheme_ThrowsNotSupportedException()
        {
            Throws<NotSupportedException>(new HttpRequestMessage(HttpMethod.Get, "foo://foo.bar"));
        }

        [Fact]
        public void Send_MajorVersionZero_ThrowsNotSupportedException()
        {
            Throws<NotSupportedException>(new HttpRequestMessage { Version = new Version(0, 42) });
        }

        [Fact]
        public void Send_TransferEncodingChunkedWithNoContent_ThrowsHttpRequestException()
        {
            var request = new HttpRequestMessage();
            request.Headers.TransferEncodingChunked = true;

            HttpRequestException exception = Throws<HttpRequestException>(request);
            Assert.IsType<InvalidOperationException>(exception.InnerException);
        }

        [Fact]
        public void Send_Http10WithTransferEncodingChunked_ThrowsNotSupportedException()
        {
            var request = new HttpRequestMessage
            {
                Content = new StringContent("foo"),
                Version = new Version(1, 0)
            };
            request.Headers.TransferEncodingChunked = true;

            Throws<NotSupportedException>(request);
        }

        private TException Throws<TException>(HttpRequestMessage request)
            where TException : Exception
        {
            var invoker = new HttpMessageInvoker(new SocketsHttpHandler());
            if (TestAsync)
            {
                Task<HttpResponseMessage> task = invoker.SendAsync(request, CancellationToken.None);
                Assert.Equal(TaskStatus.Faulted, task.Status);
                return Assert.IsType<TException>(task.Exception.InnerException);
            }
            else
            {
                return Assert.Throws<TException>(() => invoker.Send(request, CancellationToken.None));
            }
        }
    }

    public sealed class SocketsHttpHandler_RequestValidationTest_Async : SocketsHttpHandler_RequestValidationTest
    {
        protected override bool TestAsync => true;
    }

    public sealed class SocketsHttpHandler_RequestValidationTest_Sync : SocketsHttpHandler_RequestValidationTest
    {
        protected override bool TestAsync => false;
    }

    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.IsNotBrowser))]
    public abstract class SocketsHttpHandler_RequestContentLengthMismatchTest : HttpClientHandlerTestBase
    {
        public SocketsHttpHandler_RequestContentLengthMismatchTest(ITestOutputHelper output) : base(output) { }

        [Theory]
        [InlineData(0, 1)]
        [InlineData(1, 0)]
        [InlineData(1, 2)]
        [InlineData(2, 1)]
        public async Task ContentLength_DoesNotMatchRequestContentLength_Throws(int contentLength, int bytesSent)
        {
            await LoopbackServerFactory.CreateClientAndServerAsync(async uri =>
            {
                using var client = CreateHttpClient();

                var content = new ByteArrayContent(new byte[bytesSent]);
                content.Headers.ContentLength = contentLength;

                Exception ex = await Assert.ThrowsAsync<HttpRequestException>(() => client.PostAsync(uri, content));
                Assert.Contains("Content-Length", ex.Message);

                if (UseVersion.Major == 1)
                {
                    await client.GetStringAsync(uri).WaitAsync(TestHelper.PassingTestTimeout);
                }
            },
            async server =>
            {
                await IgnoreExceptions(server.HandleRequestAsync());

                // On HTTP/1.x, an exception being thrown while sending the request content will result in the connection being closed.
                // This test is ensuring that a subsequent request can succeed on a new connection.
                if (UseVersion.Major == 1)
                {
                    await server.HandleRequestAsync().WaitAsync(TestHelper.PassingTestTimeout);
                }
            });
        }
    }

    public sealed class SocketsHttpHandler_RequestContentLengthMismatchTest_Http11 : SocketsHttpHandler_RequestContentLengthMismatchTest
    {
        public SocketsHttpHandler_RequestContentLengthMismatchTest_Http11(ITestOutputHelper output) : base(output) { }
        protected override Version UseVersion => HttpVersion.Version11;
    }

    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.SupportsAlpn))]
    public sealed class SocketsHttpHandler_RequestContentLengthMismatchTest_Http2 : SocketsHttpHandler_RequestContentLengthMismatchTest
    {
        public SocketsHttpHandler_RequestContentLengthMismatchTest_Http2(ITestOutputHelper output) : base(output) { }
        protected override Version UseVersion => HttpVersion.Version20;
    }

    [ConditionalClass(typeof(HttpClientHandlerTestBase), nameof(IsHttp3Supported))]
    public sealed class SocketsHttpHandler_RequestContentLengthMismatchTest_Http3 : SocketsHttpHandler_RequestContentLengthMismatchTest
    {
        public SocketsHttpHandler_RequestContentLengthMismatchTest_Http3(ITestOutputHelper output) : base(output) { }
        protected override Version UseVersion => HttpVersion.Version30;
    }

    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.IsNotBrowser), nameof(PlatformDetection.IsTlsSupported))]
    public abstract class SocketsHttpHandler_SecurityTest : HttpClientHandlerTestBase
    {
        private readonly CertificateSetup _certificateSetup;

        public SocketsHttpHandler_SecurityTest(ITestOutputHelper output, CertificateSetup certificateSetup) : base(output)
        {
            _certificateSetup = certificateSetup;
        }

        [Fact]
        public async Task SslOptions_CustomTrust_Ok()
        {
            GenericLoopbackOptions options = new GenericLoopbackOptions() { UseSsl = true, Certificate = new X509Certificate2(_certificateSetup.ServerCert) };
            await LoopbackServerFactory.CreateClientAndServerAsync(
                async uri =>
                {
                    using HttpClientHandler handler = CreateHttpClientHandler(allowAllCertificates: false);
                    var socketsHandler = (SocketsHttpHandler)GetUnderlyingSocketsHttpHandler(handler);

                    var policy = new X509ChainPolicy()
                    {
                        RevocationMode = X509RevocationMode.NoCheck,
                        TrustMode = X509ChainTrustMode.CustomRootTrust,
                    };

                    policy.ExtraStore.AddRange(_certificateSetup.ServerChain);
                    policy.CustomTrustStore.Add(_certificateSetup.ServerChain[^1]);
                    socketsHandler.SslOptions = new SslClientAuthenticationOptions() { CertificateChainPolicy = policy, AllowTlsResume = false };
                    using HttpClient client = CreateHttpClient(handler);
                    client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact;
                    HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, uri) { Version = UseVersion, VersionPolicy = HttpVersionPolicy.RequestVersionExact };
                    // This will drive SNI and name verification
                    request.Headers.Host = "localhost";
                    HttpResponseMessage response = await client.SendAsync(request, HttpCompletionOption.ResponseContentRead);
                    Assert.Equal("foo", await response.Content.ReadAsStringAsync());
                },
                async server =>
                {
                    await server.AcceptConnectionSendResponseAndCloseAsync(content: "foo");
                }, options: options);
        }

        [Fact]
        public async Task SslOptions_InvalidName_Throws()
        {
            GenericLoopbackOptions options = new GenericLoopbackOptions() { UseSsl = true, Certificate = new X509Certificate2(_certificateSetup.ServerCert) };
            await LoopbackServerFactory.CreateClientAndServerAsync(
                async uri =>
                {
                    using HttpClientHandler handler = CreateHttpClientHandler(allowAllCertificates: false);
                    var socketsHandler = (SocketsHttpHandler)GetUnderlyingSocketsHttpHandler(handler);

                    var policy = new X509ChainPolicy()
                    {
                        RevocationMode = X509RevocationMode.NoCheck,
                        TrustMode = X509ChainTrustMode.CustomRootTrust,
                    };

                    policy.ExtraStore.AddRange(_certificateSetup.ServerChain);
                    policy.CustomTrustStore.Add(_certificateSetup.ServerChain[^1]);
                    socketsHandler.SslOptions = new SslClientAuthenticationOptions() { CertificateChainPolicy = policy, AllowTlsResume = false };
                    using HttpClient client = CreateHttpClient(handler);
                    client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact;
                    HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, uri) { Version = UseVersion, VersionPolicy = HttpVersionPolicy.RequestVersionExact };
                    // This will drive SNI and name verification
                    request.Headers.Host = Guid.NewGuid().ToString("N");

                    await Assert.ThrowsAsync<HttpRequestException>(() => client.SendAsync(request, HttpCompletionOption.ResponseContentRead));
                },
                async server =>
                {
                    try
                    {
                        await server.AcceptConnectionSendResponseAndCloseAsync(content: "foo");
                    }
                    catch { }
                    ;
                }, options: options);
        }

        [Fact]
        public async Task SslOptions_CustomPolicy_IgnoresNameMismatch()
        {
            GenericLoopbackOptions options = new GenericLoopbackOptions() { UseSsl = true, Certificate = new X509Certificate2(_certificateSetup.ServerCert) };
            await LoopbackServerFactory.CreateClientAndServerAsync(
                async uri =>
                {
                    using HttpClientHandler handler = CreateHttpClientHandler(allowAllCertificates: false);
                    var socketsHandler = (SocketsHttpHandler)GetUnderlyingSocketsHttpHandler(handler);

                    var policy = new X509ChainPolicy()
                    {
                        RevocationMode = X509RevocationMode.NoCheck,
                        TrustMode = X509ChainTrustMode.CustomRootTrust,
                        VerificationFlags = X509VerificationFlags.IgnoreInvalidName,
                    };

                    policy.ExtraStore.AddRange(_certificateSetup.ServerChain);
                    policy.CustomTrustStore.Add(_certificateSetup.ServerChain[^1]);
                    socketsHandler.SslOptions = new SslClientAuthenticationOptions() { CertificateChainPolicy = policy, AllowTlsResume = false };

                    using HttpClient client = CreateHttpClient(handler);
                    client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact;
                    HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, uri) { Version = UseVersion, VersionPolicy = HttpVersionPolicy.RequestVersionExact };
                    // This will drive SNI and name verification
                    request.Headers.Host = Guid.NewGuid().ToString("N");

                    HttpResponseMessage response = await client.SendAsync(request, HttpCompletionOption.ResponseContentRead);
                    Assert.Equal("foo", await response.Content.ReadAsStringAsync());
                },
                async server =>
                {
                    await server.AcceptConnectionSendResponseAndCloseAsync(content: "foo");
                }, options: options);
        }
    }

    public sealed class SocketsHttpHandler_SocketsHttpHandler_SecurityTest_Http11 : SocketsHttpHandler_SecurityTest, IClassFixture<CertificateSetup>
    {
        public SocketsHttpHandler_SocketsHttpHandler_SecurityTest_Http11(ITestOutputHelper output, CertificateSetup certificateSetup) : base(output, certificateSetup) { }
        protected override Version UseVersion => HttpVersion.Version11;

#if DEBUG
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        [PlatformSpecific(TestPlatforms.Linux)]
        public async Task Https_MultipleRequests_TlsResumed(bool useSocketHandler)
        {
            await LoopbackServer.CreateClientAndServerAsync(async uri =>
            {
                HttpMessageHandler handler = useSocketHandler ? CreateSocketsHttpHandler(allowAllCertificates: true) : CreateHttpClientHandler();
                using (HttpClient client = CreateHttpClient(handler))
                {
                    HttpRequestMessage request = new  HttpRequestMessage(HttpMethod.Get,uri);
                    request.Headers.Add("Host", "foo.bar");
                    request.Headers.Add("Connection", "close");

                    HttpResponseMessage response = await client.SendAsync(request);
                    Assert.Equal(HttpStatusCode.OK, response.StatusCode);

                    request = new  HttpRequestMessage(HttpMethod.Get,uri);
                    request.Headers.Add("Host", "foo.bar");
                    response = await client.SendAsync(request);
                    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                }
            },
            async server =>
            {
                await server.AcceptConnectionSendResponseAndCloseAsync();
                await server.AcceptConnectionAsync(async connection =>
                {
                    SslStream ssl = (SslStream)connection.Stream;
                    object connectionInfo = typeof(SslStream).GetField(
                                     "_connectionInfo",
                                     BindingFlags.Instance | BindingFlags.NonPublic).GetValue(ssl);

                    bool resumed = (bool)connectionInfo.GetType().GetProperty("TlsResumed").GetValue(connectionInfo);
                    Assert.True(resumed);

                    await connection.ReadRequestHeaderAndSendResponseAsync();
                });
            },
            new LoopbackServer.Options { UseSsl = true, SslProtocols = SslProtocols.Tls12 });
        }
#endif
    }

    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.SupportsAlpn))]
    public sealed class SocketsHttpHandler_SocketsHttpHandler_SecurityTest_Http2 : SocketsHttpHandler_SecurityTest, IClassFixture<CertificateSetup>
    {
        public SocketsHttpHandler_SocketsHttpHandler_SecurityTest_Http2(ITestOutputHelper output, CertificateSetup certificateSetup) : base(output, certificateSetup) { }

        protected override Version UseVersion => HttpVersion.Version20;
    }

    [ConditionalClass(typeof(HttpClientHandlerTestBase), nameof(IsHttp3Supported))]
    public sealed class SocketsHttpHandler_SocketsHttpHandler_SecurityTest_Http3 : SocketsHttpHandler_SecurityTest, IClassFixture<CertificateSetup>
    {
        public SocketsHttpHandler_SocketsHttpHandler_SecurityTest_Http3(ITestOutputHelper output, CertificateSetup certificateSetup) : base(output, certificateSetup) { }
        protected override Version UseVersion => HttpVersion.Version30;
    }

    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.IsNotBrowser))]
    public abstract class SocketsHttpHandler_HttpRequestErrorTest : HttpClientHandlerTestBase
    {
        protected SocketsHttpHandler_HttpRequestErrorTest(ITestOutputHelper output) : base(output)
        {
        }

        // On Windows7 DNS may return SocketError.NoData (WSANO_DATA), which we currently don't map to NameResolutionError.
        [Fact]
        public async Task NameResolutionError()
        {
            using HttpClient client = CreateHttpClient();
            // Without TLS support the request would fail before name resolution.
            using HttpRequestMessage message = new(HttpMethod.Get, new Uri(PlatformDetection.IsTlsSupported ? "https://BadHost" : "http://BadHost"))
            {
                Version = UseVersion,
                VersionPolicy = HttpVersionPolicy.RequestVersionExact
            };

            HttpRequestException ex = await Assert.ThrowsAsync<HttpRequestException>(() => client.SendAsync(message));
            Assert.Equal(HttpRequestError.NameResolutionError, ex.HttpRequestError);
            Assert.IsType<SocketException>(ex.InnerException);
        }

        [Fact]
        public async Task ConnectionError()
        {
            if (UseVersion.Major == 3)
            {
                return;
            }
            using Socket notListening = new(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            notListening.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            int port = ((IPEndPoint)notListening.LocalEndPoint).Port;
            Uri uri = new($"http://localhost:{port}");

            using HttpClient client = CreateHttpClient();
            using HttpRequestMessage message = new(HttpMethod.Get, uri)
            {
                Version = UseVersion,
                VersionPolicy = HttpVersionPolicy.RequestVersionExact
            };

            HttpRequestException ex = await Assert.ThrowsAsync<HttpRequestException>(() => client.SendAsync(message));
            Assert.Equal(HttpRequestError.ConnectionError, ex.HttpRequestError);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsTlsSupported))]
        public async Task SecureConnectionError()
        {
            await LoopbackServerFactory.CreateClientAndServerAsync(async uri =>
            {
                using HttpClientHandler handler = CreateHttpClientHandler();
                using HttpClient client = CreateHttpClient(handler);
                GetUnderlyingSocketsHttpHandler(handler).SslOptions = new SslClientAuthenticationOptions()
                {
                    AllowTlsResume = false,
                    RemoteCertificateValidationCallback = delegate { return false; },
                };
                using HttpRequestMessage message = new(HttpMethod.Get, uri)
                {
                    Version = UseVersion,
                    VersionPolicy = HttpVersionPolicy.RequestVersionExact
                };

                HttpRequestException ex = await Assert.ThrowsAsync<HttpRequestException>(() => client.SendAsync(message));
                Assert.Equal(HttpRequestError.SecureConnectionError, ex.HttpRequestError);
            }, async server =>
            {
                try
                {
                    await server.AcceptConnectionAsync(_ => Task.CompletedTask);
                }
                catch
                {
                }
            },
            options: new GenericLoopbackOptions() { UseSsl = true });
        }


    }

    public sealed class SocketsHttpHandler_HttpRequestErrorTest_Http11 : SocketsHttpHandler_HttpRequestErrorTest
    {
        public SocketsHttpHandler_HttpRequestErrorTest_Http11(ITestOutputHelper output) : base(output) { }
        protected override Version UseVersion => HttpVersion.Version11;
    }

    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.SupportsAlpn))]
    public sealed class SocketsHttpHandler_HttpRequestErrorTest_Http20 : SocketsHttpHandler_HttpRequestErrorTest
    {
        public SocketsHttpHandler_HttpRequestErrorTest_Http20(ITestOutputHelper output) : base(output) { }
        protected override Version UseVersion => HttpVersion.Version20;

        [Fact]
        public async Task VersionNegitioationError()
        {
            await Http11LoopbackServerFactory.Singleton.CreateClientAndServerAsync(async uri =>
            {
                using HttpClient client = CreateHttpClient();
                using HttpRequestMessage message = new(HttpMethod.Get, uri)
                {
                    Version = UseVersion,
                    VersionPolicy = HttpVersionPolicy.RequestVersionExact
                };

                HttpRequestException ex = await Assert.ThrowsAsync<HttpRequestException>(() => client.SendAsync(message));
                Assert.Equal(HttpRequestError.VersionNegotiationError, ex.HttpRequestError);
            }, async server =>
            {
                try
                {
                    await server.AcceptConnectionAsync(_ => Task.CompletedTask);
                }
                catch
                {
                }
            },
            options: new GenericLoopbackOptions() { UseSsl = true });
        }
    }

    [ConditionalClass(typeof(HttpClientHandlerTestBase), nameof(IsHttp3Supported))]
    public sealed class SocketsHttpHandler_HttpRequestErrorTest_Http30 : SocketsHttpHandler_HttpRequestErrorTest
    {
        public SocketsHttpHandler_HttpRequestErrorTest_Http30(ITestOutputHelper output) : base(output) { }
        protected override Version UseVersion => HttpVersion.Version30;
    }

    public class MySsl : SslStream
    {
        public MySsl(Stream stream) : base(stream)
        {
        }
    }
}
