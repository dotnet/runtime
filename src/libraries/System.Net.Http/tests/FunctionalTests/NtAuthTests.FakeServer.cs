// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.Tracing;
using System.Linq;
using System.Net.Security;
using System.Net.Sockets;
using System.Net.Test.Common;
using System.Security.Principal;
using System.Threading.Tasks;

using Microsoft.DotNet.RemoteExecutor;
using Xunit;
using Xunit.Abstractions;

namespace System.Net.Http.Functional.Tests
{
    public partial class NtAuthTests : IClassFixture<NtAuthServers>
    {
        public static bool IsNtlmAvailable =>
            Capability.IsNtlmInstalled() || OperatingSystem.IsAndroid() || OperatingSystem.IsTvOS();

        public static bool IsNtlmAndAlpnAvailable => IsNtlmAvailable && PlatformDetection.SupportsAlpn;

        public static bool IsNtlmAndRemoteExecutorAvailable => IsNtlmAvailable && RemoteExecutor.IsSupported;

        private static NetworkCredential s_testCredentialRight = new NetworkCredential("rightusername", "rightpassword");

        internal static async Task<int> HandleAuthenticationRequestWithFakeServer(LoopbackServer.Connection connection, bool useNtlm)
        {
            HttpRequestData request = await connection.ReadRequestDataAsync();
            FakeNtlmServer? fakeNtlmServer = null;
            FakeNegotiateServer? fakeNegotiateServer = null;
            string authHeader = null;
            int successfulResponseCount = 0;

            foreach (HttpHeaderData header in request.Headers)
            {
                if (header.Name == "Authorization")
                {
                    authHeader = header.Value;
                    break;
                }
            }

            if (string.IsNullOrEmpty(authHeader))
            {
                // This is initial request, we reject with showing supported mechanisms.
                if (useNtlm)
                {
                    authHeader = "WWW-Authenticate: NTLM\r\n";
                }
                else
                {
                    authHeader = "WWW-Authenticate: Negotiate\r\n";
                }

                await connection.SendResponseAsync(HttpStatusCode.Unauthorized, authHeader).ConfigureAwait(false);
                connection.CompleteRequestProcessing();

                // Read next requests and fall-back to loop bellow to process it.
                request = await connection.ReadRequestDataAsync();
            }

            bool isAuthenticated = false;
            do
            {
                foreach (HttpHeaderData header in request.Headers)
                {
                    if (header.Name == "Authorization")
                    {
                        authHeader = header.Value;
                        break;
                    }
                }

                Assert.NotNull(authHeader);
                var tokens = authHeader.Split(' ', 2, StringSplitOptions.TrimEntries);
                // Should be type and base64 encoded blob
                Assert.Equal(2, tokens.Length);

                if (fakeNtlmServer == null)
                {
                    fakeNtlmServer = new FakeNtlmServer(s_testCredentialRight) { ForceNegotiateVersion = true };
                    if (!useNtlm)
                    {
                        fakeNegotiateServer = new FakeNegotiateServer(fakeNtlmServer);
                    }
                }

                byte[]? outBlob;

                if (fakeNegotiateServer != null)
                {
                    outBlob = fakeNegotiateServer.GetOutgoingBlob(Convert.FromBase64String(tokens[1]));
                    isAuthenticated = fakeNegotiateServer.IsAuthenticated;
                }
                else
                {
                    outBlob = fakeNtlmServer.GetOutgoingBlob(Convert.FromBase64String(tokens[1]));
                    isAuthenticated = fakeNtlmServer.IsAuthenticated;
                }

                if (outBlob != null)
                {
                    authHeader = $"WWW-Authenticate: {tokens[0]} {Convert.ToBase64String(outBlob)}\r\n";
                    if (isAuthenticated)
                    {
                        authHeader += "Connection: close\r\n";
                        successfulResponseCount++;
                    }

                    await connection.SendResponseAsync(isAuthenticated ? HttpStatusCode.OK : HttpStatusCode.Unauthorized, authHeader);

                    if (!isAuthenticated)
                    {
                        connection.CompleteRequestProcessing();
                        request = await connection.ReadRequestDataAsync();
                    }
                }
                else if (isAuthenticated)
                {
                    successfulResponseCount++;
                    await connection.SendResponseAsync(HttpStatusCode.OK, "Connection: close\r\n");
                }
            }
            while (!isAuthenticated);

            fakeNtlmServer?.Dispose();

            return successfulResponseCount;
        }

        private static HttpAgnosticOptions CreateHttpAgnosticOptions() => new HttpAgnosticOptions
        {
            UseSsl = true,
            SslApplicationProtocols = new List<SslApplicationProtocol>
            {
                SslApplicationProtocol.Http2,
                SslApplicationProtocol.Http11
            }
        };

        private static SocketsHttpHandler CreateCredentialHandler() => new SocketsHttpHandler
        {
            Credentials = s_testCredentialRight,
            SslOptions = new SslClientAuthenticationOptions
            {
                RemoteCertificateValidationCallback = delegate { return true; }
            }
        };

        [ConditionalTheory(typeof(NtAuthTests), nameof(IsNtlmAvailable))]
        [InlineData(true)]
        [InlineData(false)]
        [SkipOnPlatform(TestPlatforms.Browser, "Credentials and HttpListener is not supported on Browser")]
        public async Task DefaultHandler_FakeServer_Success(bool useNtlm)
        {
            await LoopbackServer.CreateClientAndServerAsync(
                async uri =>
                {
                    HttpRequestMessage requestMessage = new HttpRequestMessage(HttpMethod.Get, uri);
                    requestMessage.Version = new Version(1, 1);

                    HttpMessageHandler handler = new HttpClientHandler() { Credentials = s_testCredentialRight };
                    using (var client = new HttpClient(handler))
                    {
                        HttpResponseMessage response = await client.SendAsync(requestMessage);
                        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                    }
                },
                async server =>
                {
                    await server.AcceptConnectionAsync(async connection =>
                    {
                        await HandleAuthenticationRequestWithFakeServer(connection, useNtlm);
                    }).ConfigureAwait(false);
                });
        }

        [ConditionalTheory(nameof(IsNtlmAndRemoteExecutorAvailable))]
        [InlineData("\uFF11\uFF12\uFF17.\uFF10.\uFF10.\uFF11", "", false)]
        [InlineData("127.0.0.1", "", false)]
        [InlineData("[::1]", "", false)]
        [InlineData("localhost", "", true)]
        [InlineData("\uFF11\uFF12\uFF17.\uFF10.\uFF10.\uFF11", "custom.example:9876", false)]
        [SkipOnPlatform(TestPlatforms.Browser, "Credentials and HttpListener are not supported on Browser")]
        public async Task AuthenticationSpn_UsesNormalizedHostWithoutReverseLookup(string host, string hostHeader, bool expectDns)
        {
            await RemoteExecutor.Invoke(async (host, hostHeader, expectDnsString) =>
            {
                bool expectDns = bool.Parse(expectDnsString);
                AppContext.SetSwitch("System.Net.Http.UsePortInSpn", true);
                string expectedHost = hostHeader.Length != 0 ? hostHeader :
                    expectDns ? (await Dns.GetHostEntryAsync(host)).HostName : new Uri($"http://{host}/").IdnHost;

                using ActivityRecorder dnsRecorder = new("Experimental.System.Net.NameResolution", "Experimental.System.Net.NameResolution.DnsLookup") { VerifyParent = false };
                using TestEventListener listener = new("Private.InternalDiagnostics.System.Net.Http", EventLevel.Verbose);
                ConcurrentQueue<string> messages = new();
                await listener.RunWithCallbackAsync(e =>
                {
                    if (e.Payload?.Count == 3 && e.Payload[2] is string message)
                    {
                        messages.Enqueue(message);
                    }
                }, async () =>
                {
                    await LoopbackServer.CreateClientAndServerAsync(
                        async serverUri =>
                        {
                            using SocketsHttpHandler handler = new()
                            {
                                Credentials = s_testCredentialRight,
                                UseProxy = false,
                                ConnectCallback = async (_, cancellationToken) =>
                                {
                                    Socket socket = new(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                                    try
                                    {
                                        await socket.ConnectAsync(IPAddress.Loopback, serverUri.Port, cancellationToken);
                                        return new NetworkStream(socket, ownsSocket: true);
                                    }
                                    catch
                                    {
                                        socket.Dispose();
                                        throw;
                                    }
                                }
                            };
                            using HttpClient client = new(handler);
                            using HttpRequestMessage request = new(HttpMethod.Get, $"http://{host}:{serverUri.Port}/");
                            if (hostHeader.Length != 0)
                            {
                                request.Headers.Host = hostHeader;
                            }

                            using HttpResponseMessage response = await client.SendAsync(request);
                            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

                            string spnHost = hostHeader.Length != 0 ? expectedHost : $"{expectedHost}:{serverUri.Port}";
                            Assert.Contains($"Authentication: Ntlm, SPN: HTTP/{spnHost}", messages);
                        },
                        async server => await server.AcceptConnectionAsync(
                            async connection => await HandleAuthenticationRequestWithFakeServer(connection, useNtlm: true)));
                });
                dnsRecorder.VerifyActivityRecorded(expectDns ? 1 : 0);
            }, host, hostHeader, expectDns.ToString()).DisposeAsync();
        }

        [ConditionalTheory(nameof(IsNtlmAndAlpnAvailable))]
        [InlineData(true)]
        [InlineData(false)]
        [SkipOnPlatform(TestPlatforms.Browser, "Credentials and HttpListener is not supported on Browser")]
        public async Task Http2_SessionAuthChallenge_DowngradesPoolToHttp11(bool useNtlm)
        {
            // When an HTTP/2 request receives a session-based auth challenge (NTLM/Negotiate),
            // the pool should skip HTTP/2 for future requests that can use HTTP/1.1
            // and retry the current request on HTTP/1.1.
            await HttpAgnosticLoopbackServer.CreateClientAndServerAsync(
                async uri =>
                {
                    using SocketsHttpHandler handler = CreateCredentialHandler();
                    using var client = new HttpClient(handler);

                    var request = new HttpRequestMessage(HttpMethod.Get, uri);
                    request.Version = HttpVersion.Version20;
                    request.VersionPolicy = HttpVersionPolicy.RequestVersionOrLower;

                    HttpResponseMessage response = await client.SendAsync(request);

                    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                    Assert.Equal(HttpVersion.Version11, response.Version);
                },
                async server =>
                {
                    // First connection: HTTP/2 (via ALPN). Read request, send 401 with session auth challenge.
                    await server.AcceptConnectionAsync(async connection =>
                    {
                        var h2 = (Http2LoopbackConnection)connection;
                        int streamId = await h2.ReadRequestHeaderAsync();

                        string authScheme = useNtlm ? "NTLM" : "Negotiate";
                        await h2.SendResponseHeadersAsync(streamId, endStream: true, HttpStatusCode.Unauthorized,
                            headers: new[] { new HttpHeaderData("WWW-Authenticate", authScheme) });
                    });

                    // Second connection: HTTP/1.1 (pool disabled HTTP/2). Handle auth.
                    await server.AcceptConnectionAsync(async connection =>
                    {
                        Assert.IsType<LoopbackServer.Connection>(connection);
                        await HandleAuthenticationRequestWithFakeServer((LoopbackServer.Connection)connection, useNtlm);
                    });
                },
                httpOptions: CreateHttpAgnosticOptions());
        }

        [ConditionalTheory(nameof(IsNtlmAndAlpnAvailable))]
        [InlineData(true)]
        [InlineData(false)]
        [SkipOnPlatform(TestPlatforms.Browser, "Credentials and HttpListener is not supported on Browser")]
        public async Task Http2_SessionAuthChallenge_Http11RequestVersionOrHigher_DowngradesToHttp11(bool useNtlm)
        {
            // A request with Version=1.1 and RequestVersionOrHigher over TLS gets upgraded to HTTP/2.
            // When it receives a session auth challenge, it should still be retried on HTTP/1.1,
            // since the request's version (1.1) allows falling back to HTTP/1.1.
            await HttpAgnosticLoopbackServer.CreateClientAndServerAsync(
                async uri =>
                {
                    using SocketsHttpHandler handler = CreateCredentialHandler();
                    using var client = new HttpClient(handler);

                    var request = new HttpRequestMessage(HttpMethod.Get, uri);
                    request.Version = HttpVersion.Version11;
                    request.VersionPolicy = HttpVersionPolicy.RequestVersionOrHigher;

                    HttpResponseMessage response = await client.SendAsync(request);

                    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                    Assert.Equal(HttpVersion.Version11, response.Version);
                },
                async server =>
                {
                    // First connection: HTTP/2 (via ALPN, since Version=1.1 + RequestVersionOrHigher + TLS).
                    // Read request, send 401 with session auth challenge.
                    await server.AcceptConnectionAsync(async connection =>
                    {
                        var h2 = (Http2LoopbackConnection)connection;
                        int streamId = await h2.ReadRequestHeaderAsync();

                        string authScheme = useNtlm ? "NTLM" : "Negotiate";
                        await h2.SendResponseHeadersAsync(streamId, endStream: true, HttpStatusCode.Unauthorized,
                            headers: new[] { new HttpHeaderData("WWW-Authenticate", authScheme) });
                    });

                    // Second connection: HTTP/1.1 (pool skips HTTP/2 for this request). Handle auth.
                    await server.AcceptConnectionAsync(async connection =>
                    {
                        Assert.IsType<LoopbackServer.Connection>(connection);
                        await HandleAuthenticationRequestWithFakeServer((LoopbackServer.Connection)connection, useNtlm);
                    });
                },
                httpOptions: CreateHttpAgnosticOptions());
        }

        [ConditionalTheory(nameof(IsNtlmAndAlpnAvailable))]
        [InlineData(true)]
        [InlineData(false)]
        [SkipOnPlatform(TestPlatforms.Browser, "Credentials and HttpListener is not supported on Browser")]
        public async Task Http2_SessionAuthChallenge_SubsequentRequestsUseHttp11(bool useNtlm)
        {
            // After the pool downgrades to HTTP/1.1 due to session auth, subsequent requests
            // should also use HTTP/1.1 without attempting HTTP/2.
            await HttpAgnosticLoopbackServer.CreateClientAndServerAsync(
                async uri =>
                {
                    using SocketsHttpHandler handler = CreateCredentialHandler();
                    using var client = new HttpClient(handler);

                    // First request: triggers pool downgrade.
                    var request1 = new HttpRequestMessage(HttpMethod.Get, uri);
                    request1.Version = HttpVersion.Version20;
                    request1.VersionPolicy = HttpVersionPolicy.RequestVersionOrLower;

                    HttpResponseMessage response1 = await client.SendAsync(request1);
                    Assert.Equal(HttpStatusCode.OK, response1.StatusCode);
                    Assert.Equal(HttpVersion.Version11, response1.Version);

                    // Second request on the same handler: should go directly to HTTP/1.1
                    // without trying HTTP/2 first (no extra roundtrip).
                    var request2 = new HttpRequestMessage(HttpMethod.Get, uri);
                    request2.Version = HttpVersion.Version20;
                    request2.VersionPolicy = HttpVersionPolicy.RequestVersionOrLower;

                    HttpResponseMessage response2 = await client.SendAsync(request2);
                    Assert.Equal(HttpStatusCode.OK, response2.StatusCode);
                    Assert.Equal(HttpVersion.Version11, response2.Version);
                },
                async server =>
                {
                    // First connection: HTTP/2. Read request, send 401 auth challenge.
                    await server.AcceptConnectionAsync(async connection =>
                    {
                        var h2 = (Http2LoopbackConnection)connection;
                        int streamId = await h2.ReadRequestHeaderAsync();

                        string authScheme = useNtlm ? "NTLM" : "Negotiate";
                        await h2.SendResponseHeadersAsync(streamId, endStream: true, HttpStatusCode.Unauthorized,
                            headers: new[] { new HttpHeaderData("WWW-Authenticate", authScheme) });
                    });

                    // Second connection: HTTP/1.1. Handle auth for first request.
                    await server.AcceptConnectionAsync(async connection =>
                    {
                        Assert.IsType<LoopbackServer.Connection>(connection);
                        int successfulResponseCount = await HandleAuthenticationRequestWithFakeServer((LoopbackServer.Connection)connection, useNtlm);
                        Assert.Equal(1, successfulResponseCount);
                    });

                    // Third connection: HTTP/1.1 for second request after the authenticated connection was closed.
                    await server.AcceptConnectionAsync(async connection =>
                    {
                        Assert.IsType<LoopbackServer.Connection>(connection);
                        await connection.HandleRequestAsync(HttpStatusCode.OK);
                    });
                },
                httpOptions: CreateHttpAgnosticOptions());
        }

        [ConditionalTheory(nameof(IsNtlmAvailable))]
        [InlineData(true)]
        [InlineData(false)]
        [SkipOnPlatform(TestPlatforms.Browser, "Credentials and HttpListener is not supported on Browser")]
        public async Task Http2_SessionAuthChallenge_ExactVersionPolicy_Returns401(bool useNtlm)
        {
            // When the version policy is RequestVersionExact, we can't downgrade.
            // The 401 response should be returned as-is.
            await Http2LoopbackServer.CreateClientAndServerAsync(
                async uri =>
                {
                    var request = new HttpRequestMessage(HttpMethod.Get, uri);
                    request.Version = HttpVersion.Version20;
                    request.VersionPolicy = HttpVersionPolicy.RequestVersionExact;

                    using SocketsHttpHandler handler = CreateCredentialHandler();
                    using var client = new HttpClient(handler);

                    HttpResponseMessage response = await client.SendAsync(request);

                    Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
                    Assert.Equal(HttpVersion.Version20, response.Version);
                    Assert.True(response.Headers.WwwAuthenticate.Count > 0);
                },
                async server =>
                {
                    Http2LoopbackConnection connection = await server.EstablishConnectionAsync();
                    int streamId = await connection.ReadRequestHeaderAsync();

                    string authScheme = useNtlm ? "NTLM" : "Negotiate";
                    await connection.SendResponseHeadersAsync(streamId, endStream: true, HttpStatusCode.Unauthorized,
                        headers: new[] { new HttpHeaderData("WWW-Authenticate", authScheme) });
                });
        }

        [ConditionalTheory(nameof(IsNtlmAvailable))]
        [InlineData(true)]
        [InlineData(false)]
        [SkipOnPlatform(TestPlatforms.Browser, "Credentials and HttpListener is not supported on Browser")]
        public async Task Http2_SessionAuthChallenge_WithContent_Returns401(bool useNtlm)
        {
            // Requests with content can't be safely retried, so the 401 should be returned.
            await Http2LoopbackServer.CreateClientAndServerAsync(
                async uri =>
                {
                    var request = new HttpRequestMessage(HttpMethod.Post, uri);
                    request.Version = HttpVersion.Version20;
                    request.VersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
                    request.Content = new StringContent("test content");

                    using SocketsHttpHandler handler = CreateCredentialHandler();
                    using var client = new HttpClient(handler);

                    HttpResponseMessage response = await client.SendAsync(request);

                    Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
                    Assert.Equal(HttpVersion.Version20, response.Version);
                    Assert.True(response.Headers.WwwAuthenticate.Count > 0);
                },
                async server =>
                {
                    Http2LoopbackConnection connection = await server.EstablishConnectionAsync();
                    int streamId = await connection.ReadRequestHeaderAsync(expectEndOfStream: false);
                    await connection.ReadBodyAsync();

                    string authScheme = useNtlm ? "NTLM" : "Negotiate";
                    await connection.SendResponseHeadersAsync(streamId, endStream: true, HttpStatusCode.Unauthorized,
                        headers: new[] { new HttpHeaderData("WWW-Authenticate", authScheme) });
                });
        }

        [ConditionalTheory(nameof(IsNtlmAndAlpnAvailable))]
        [InlineData(true)]
        [InlineData(false)]
        [SkipOnPlatform(TestPlatforms.Browser, "Credentials and HttpListener is not supported on Browser")]
        public async Task Http2_SessionAuthChallenge_PostSetsFlag_SubsequentGetUsesHttp11(bool useNtlm)
        {
            // A POST with content that gets a session auth challenge can't be retried,
            // but it should still set the pool flag so that subsequent downgradeable
            // requests (like GET) go directly to HTTP/1.1.
            await HttpAgnosticLoopbackServer.CreateClientAndServerAsync(
                async uri =>
                {
                    using SocketsHttpHandler handler = CreateCredentialHandler();
                    using var client = new HttpClient(handler);

                    // First request: POST with content gets 401. Can't retry, but sets the flag.
                    var postRequest = new HttpRequestMessage(HttpMethod.Post, uri);
                    postRequest.Version = HttpVersion.Version20;
                    postRequest.VersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
                    postRequest.Content = new StringContent("test content");

                    HttpResponseMessage postResponse = await client.SendAsync(postRequest);
                    Assert.Equal(HttpStatusCode.Unauthorized, postResponse.StatusCode);
                    Assert.Equal(HttpVersion.Version20, postResponse.Version);

                    // Second request: GET without content. Should go directly to HTTP/1.1
                    // because the pool flag was set by the POST's auth challenge.
                    var getRequest = new HttpRequestMessage(HttpMethod.Get, uri);
                    getRequest.Version = HttpVersion.Version20;
                    getRequest.VersionPolicy = HttpVersionPolicy.RequestVersionOrLower;

                    HttpResponseMessage getResponse = await client.SendAsync(getRequest);
                    Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
                    Assert.Equal(HttpVersion.Version11, getResponse.Version);
                },
                async server =>
                {
                    // First connection: HTTP/2. POST with content gets 401 auth challenge.
                    await server.AcceptConnectionAsync(async connection =>
                    {
                        var h2 = (Http2LoopbackConnection)connection;
                        int streamId = await h2.ReadRequestHeaderAsync(expectEndOfStream: false);
                        await h2.ReadBodyAsync();

                        string authScheme = useNtlm ? "NTLM" : "Negotiate";
                        await h2.SendResponseHeadersAsync(streamId, endStream: true, HttpStatusCode.Unauthorized,
                            headers: new[] { new HttpHeaderData("WWW-Authenticate", authScheme) });
                    });

                    // Second connection: HTTP/1.1 for the GET (pool flag was set by POST).
                    await server.AcceptConnectionAsync(async connection =>
                    {
                        Assert.IsType<LoopbackServer.Connection>(connection);
                        await HandleAuthenticationRequestWithFakeServer((LoopbackServer.Connection)connection, useNtlm);
                    });
                },
                httpOptions: CreateHttpAgnosticOptions());
        }

        [ConditionalFact(nameof(IsNtlmAndAlpnAvailable))]
        [SkipOnPlatform(TestPlatforms.Browser, "Credentials and HttpListener is not supported on Browser")]
        public async Task Http2_SessionAuthChallenge_Http2OnlyRequestsStillWork()
        {
            // After a session auth challenge triggers the downgrade flag,
            // HTTP/2-only requests (RequestVersionExact) should still use HTTP/2 normally.
            await HttpAgnosticLoopbackServer.CreateClientAndServerAsync(
                async uri =>
                {
                    using SocketsHttpHandler handler = CreateCredentialHandler();
                    using var client = new HttpClient(handler);

                    // First request: downgradeable, triggers the session auth flag.
                    var request1 = new HttpRequestMessage(HttpMethod.Get, uri);
                    request1.Version = HttpVersion.Version20;
                    request1.VersionPolicy = HttpVersionPolicy.RequestVersionOrLower;

                    HttpResponseMessage response1 = await client.SendAsync(request1);
                    Assert.Equal(HttpStatusCode.OK, response1.StatusCode);
                    Assert.Equal(HttpVersion.Version11, response1.Version);

                    // Second request: HTTP/2-only. Should still use HTTP/2 despite the flag.
                    var request2 = new HttpRequestMessage(HttpMethod.Get, uri);
                    request2.Version = HttpVersion.Version20;
                    request2.VersionPolicy = HttpVersionPolicy.RequestVersionExact;

                    HttpResponseMessage response2 = await client.SendAsync(request2);
                    Assert.Equal(HttpStatusCode.OK, response2.StatusCode);
                    Assert.Equal(HttpVersion.Version20, response2.Version);
                },
                async server =>
                {
                    // First connection: HTTP/2. Send 401 auth challenge.
                    await server.AcceptConnectionAsync(async connection =>
                    {
                        var h2 = (Http2LoopbackConnection)connection;
                        int streamId = await h2.ReadRequestHeaderAsync();

                        await h2.SendResponseHeadersAsync(streamId, endStream: true, HttpStatusCode.Unauthorized,
                            headers: new[] { new HttpHeaderData("WWW-Authenticate", "NTLM") });
                    });

                    // Second connection: HTTP/1.1. Handle auth for the downgradeable request.
                    await server.AcceptConnectionAsync(async connection =>
                    {
                        Assert.IsType<LoopbackServer.Connection>(connection);
                        await HandleAuthenticationRequestWithFakeServer((LoopbackServer.Connection)connection, useNtlm: true);
                    });

                    // Third connection: HTTP/2 for the HTTP/2-only request. Serve normally.
                    await server.AcceptConnectionAsync(async connection =>
                    {
                        var h2 = (Http2LoopbackConnection)connection;
                        int streamId = await h2.ReadRequestHeaderAsync();
                        await h2.SendResponseHeadersAsync(streamId, endStream: true, HttpStatusCode.OK);
                    });
                },
                httpOptions: CreateHttpAgnosticOptions());
        }

        [ConditionalTheory(nameof(IsNtlmAvailable))]
        [InlineData(true)]
        [InlineData(false)]
        [SkipOnPlatform(TestPlatforms.Browser, "Credentials and HttpListener is not supported on Browser")]
        public async Task Http2_SessionAuthChallenge_AuthDisabledAfterRedirect_Returns401(bool useNtlm)
        {
            // When auth is disabled on a request (e.g., due to a redirect with non-CredentialCache credentials),
            // the handler should NOT retry/downgrade, even if other conditions are met.
            // Auth is disabled by the redirect handler when credentials are NetworkCredential (not CredentialCache).
            await Http2LoopbackServer.CreateClientAndServerAsync(
                async uri =>
                {
                    var request = new HttpRequestMessage(HttpMethod.Get, uri);
                    request.Version = HttpVersion.Version20;
                    request.VersionPolicy = HttpVersionPolicy.RequestVersionOrLower;

                    // Use NetworkCredential (not CredentialCache) so auth gets disabled on redirect.
                    using SocketsHttpHandler handler = CreateCredentialHandler();
                    using var client = new HttpClient(handler);

                    HttpResponseMessage response = await client.SendAsync(request);

                    // Should get 401 because auth was disabled after the redirect.
                    Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
                    Assert.Equal(HttpVersion.Version20, response.Version);
                    Assert.True(response.Headers.WwwAuthenticate.Count > 0);
                },
                async server =>
                {
                    Http2LoopbackConnection connection = await server.EstablishConnectionAsync();

                    // First request: respond with a redirect (to the same server).
                    int streamId1 = await connection.ReadRequestHeaderAsync();
                    await connection.SendResponseHeadersAsync(streamId1, endStream: true, HttpStatusCode.Redirect,
                        headers: new[] { new HttpHeaderData("Location", server.Address.AbsoluteUri) });

                    // Second request (after redirect): send session auth challenge.
                    // Auth is now disabled on the request due to the redirect with NetworkCredential.
                    int streamId2 = await connection.ReadRequestHeaderAsync();
                    string authScheme = useNtlm ? "NTLM" : "Negotiate";
                    await connection.SendResponseHeadersAsync(streamId2, endStream: true, HttpStatusCode.Unauthorized,
                        headers: new[] { new HttpHeaderData("WWW-Authenticate", authScheme) });
                });
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.Browser | TestPlatforms.Windows, "DefaultCredentials are unsupported for NTLM on Unix / Managed implementation")]
        public async Task DefaultHandler_FakeServer_DefaultCredentials()
        {
            await LoopbackServer.CreateClientAndServerAsync(
                async uri =>
                {
                    HttpRequestMessage requestMessage = new HttpRequestMessage(HttpMethod.Get, uri);
                    requestMessage.Version = new Version(1, 1);

                    HttpMessageHandler handler = new HttpClientHandler() { Credentials = CredentialCache.DefaultCredentials };
                    using (var client = new HttpClient(handler))
                    {
                        HttpResponseMessage response = await client.SendAsync(requestMessage);
                        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
                    }
                },
                async server =>
                {
                    await server.AcceptConnectionAsync(async connection =>
                    {
                        var authHeader = "WWW-Authenticate: NTLM\r\n";
                        await connection.SendResponseAsync(HttpStatusCode.Unauthorized, authHeader).ConfigureAwait(false);
                        connection.CompleteRequestProcessing();
                    }).ConfigureAwait(false);
                });
        }
    }
}
