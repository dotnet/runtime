// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http.Headers;
#if !NETFRAMEWORK
using System.Net.Quic;
#endif
using System.Net.Test.Common;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.DotNet.XUnitExtensions;
using Xunit;
using Xunit.Abstractions;

namespace System.Net.Http.Functional.Tests
{
    using Configuration = System.Net.Test.Common.Configuration;

#if WINHTTPHANDLER_TEST
    using HttpClientHandler = System.Net.Http.WinHttpClientHandler;
#endif
    // Note:  Disposing the HttpClient object automatically disposes the handler within. So, it is not necessary
    // to separately Dispose (or have a 'using' statement) for the handler.
    public abstract class HttpClientHandlerTest : HttpClientHandlerTestBase
    {
        public static bool IsNotWinHttpHandler = !IsWinHttpHandler;

        public HttpClientHandlerTest(ITestOutputHelper output) : base(output)
        {
        }

        [Fact]
        public void CookieContainer_SetNull_ThrowsArgumentNullException()
        {
            using (HttpClientHandler handler = CreateHttpClientHandler())
            {
                Assert.Throws<ArgumentNullException>(() => handler.CookieContainer = null);
            }
        }

        [SkipOnPlatform(TestPlatforms.Browser, "Credentials is not supported on Browser")]
        public void Ctor_ExpectedDefaultPropertyValues_CommonPlatform()
        {
            using (HttpClientHandler handler = CreateHttpClientHandler())
            {
                Assert.Equal(DecompressionMethods.None, handler.AutomaticDecompression);
                Assert.True(handler.AllowAutoRedirect);
                Assert.Equal(ClientCertificateOption.Manual, handler.ClientCertificateOptions);
                CookieContainer cookies = handler.CookieContainer;
                Assert.NotNull(cookies);
                Assert.Equal(0, cookies.Count);
                Assert.Null(handler.Credentials);
                Assert.Equal(50, handler.MaxAutomaticRedirections);
                Assert.NotNull(handler.Properties);
                Assert.Null(handler.Proxy);
                Assert.True(handler.SupportsAutomaticDecompression);
                Assert.True(handler.UseCookies);
                Assert.False(handler.UseDefaultCredentials);
                Assert.True(handler.UseProxy);
            }
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsTlsSupported))]
        [SkipOnPlatform(TestPlatforms.Browser, "MaxResponseHeadersLength is not supported on Browser")]
        public void Ctor_ExpectedDefaultPropertyValues()
        {
            using (HttpClientHandler handler = CreateHttpClientHandler())
            {
                Assert.Equal(64, handler.MaxResponseHeadersLength);
                Assert.False(handler.PreAuthenticate);
                Assert.True(handler.SupportsProxy);
                Assert.True(handler.SupportsRedirectConfiguration);
                Assert.False(handler.CheckCertificateRevocationList);

                // Changes from .NET Framework.
                Assert.Equal(0, handler.MaxRequestContentBufferSize);
                Assert.Equal(SslProtocols.None, handler.SslProtocols);
            }
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.Browser, "Credentials is not supported on Browser")]
        public void Credentials_SetGet_Roundtrips()
        {
            if (IsWasiHttpHandler)
            {
                // WasiHttpHandler doesn't support Credentials.
                return;
            }

            using (HttpClientHandler handler = CreateHttpClientHandler())
            {
                var creds = new NetworkCredential("username", "password", "domain");

                handler.Credentials = null;
                Assert.Null(handler.Credentials);

                handler.Credentials = creds;
                Assert.Same(creds, handler.Credentials);

                handler.Credentials = CredentialCache.DefaultCredentials;
                Assert.Same(CredentialCache.DefaultCredentials, handler.Credentials);
            }
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(0)]
        [SkipOnPlatform(TestPlatforms.Browser, "MaxAutomaticRedirections not supported on Browser")]
        public void MaxAutomaticRedirections_InvalidValue_Throws(int redirects)
        {
            using (HttpClientHandler handler = CreateHttpClientHandler())
            {
                if (!handler.SupportsRedirectConfiguration)
                {
                    return;
                }

                Assert.Throws<ArgumentOutOfRangeException>(() => handler.MaxAutomaticRedirections = redirects);
            }
        }

#if !WINHTTPHANDLER_TEST
        [Theory]
        [InlineData(-1)]
        [InlineData((long)int.MaxValue + (long)1)]
        public void MaxRequestContentBufferSize_SetInvalidValue_ThrowsArgumentOutOfRangeException(long value)
        {
            using (HttpClientHandler handler = CreateHttpClientHandler())
            {
                Assert.Throws<ArgumentOutOfRangeException>(() => handler.MaxRequestContentBufferSize = value);
            }
        }
#endif

        [Fact]
        public void Properties_Get_CountIsZero()
        {
            using (HttpClientHandler handler = CreateHttpClientHandler())
            {
                IDictionary<string, object> dict = handler.Properties;
                Assert.Same(dict, handler.Properties);
                Assert.Equal(0, dict.Count);
            }
        }

        [Fact]
        public void Properties_AddItemToDictionary_ItemPresent()
        {
            using (HttpClientHandler handler = CreateHttpClientHandler())
            {
                IDictionary<string, object> dict = handler.Properties;

                var item = new object();
                dict.Add("item", item);

                object value;
                Assert.True(dict.TryGetValue("item", out value));
                Assert.Equal(item, value);
            }
        }

        [ConditionalFact]
        [SkipOnPlatform(TestPlatforms.Browser, "ServerCertificateCustomValidationCallback not supported on Browser")]
        [SkipOnPlatform(TestPlatforms.Wasi, "System.Net.NetworkInformation is not supported on WASI")]
        public async Task GetAsync_IPv6LinkLocalAddressUri_Success()
        {
            if (IsWinHttpHandler && UseVersion >= HttpVersion20.Value)
            {
                return;
            }

            if (UseVersion == HttpVersion30)
            {
                return;
            }

            using HttpClientHandler handler = CreateHttpClientHandler(allowAllCertificates: true);
            using HttpClient client = CreateHttpClient(handler);

            var options = new GenericLoopbackOptions { Address = Configuration.Sockets.LinkLocalAddress };
            if (options.Address == null)
            {
                throw new SkipTestException("Unable to find valid IPv6 LL address.");
            }

            await LoopbackServerFactory.CreateServerAsync(async (server, url) =>
            {
                _output.WriteLine(url.ToString());
                await TestHelper.WhenAllCompletedOrAnyFailed(
                    server.AcceptConnectionSendResponseAndCloseAsync(),
                    client.SendAsync(CreateRequest(HttpMethod.Get, url, UseVersion, true)));
            }, options: options);
        }

        [ConditionalTheory]
        [MemberData(nameof(GetAsync_IPBasedUri_Success_MemberData))]
        public async Task GetAsync_IPBasedUri_Success(IPAddress address)
        {
            if (IsWinHttpHandler && UseVersion >= HttpVersion20.Value)
            {
                return;
            }

            if (UseVersion == HttpVersion30)
            {
                return;
            }

            using HttpClientHandler handler = CreateHttpClientHandler(allowAllCertificates: true);
            using HttpClient client = CreateHttpClient(handler);

            var options = new GenericLoopbackOptions { Address = address };

            await LoopbackServerFactory.CreateServerAsync(async (server, url) =>
            {
                _output.WriteLine(url.ToString());
                await TestHelper.WhenAllCompletedOrAnyFailed(
                    server.AcceptConnectionSendResponseAndCloseAsync(),
                    client.SendAsync(CreateRequest(HttpMethod.Get, url, UseVersion, true)));
            }, options: options);
        }

        public static IEnumerable<object[]> GetAsync_IPBasedUri_Success_MemberData()
        {
            foreach (var addr in new[] { IPAddress.Loopback, IPAddress.IPv6Loopback })
            {
                if (addr != null)
                {
                    yield return new object[] { addr };
                }
            }
        }

        [ConditionalTheory(typeof(HttpClientHandlerTest), nameof(IsNotWinHttpHandler))]
        [InlineData("[::1234]", "[::1234]")]
        [InlineData("[::1234]:8080", "[::1234]:8080")]
        [InlineData("[fe80::9c3a:b64d:6249:1de8%2]", "[fe80::9c3a:b64d:6249:1de8]")]
        [SkipOnPlatform(TestPlatforms.Browser, "Proxy not supported on Browser")]
        public async Task GetAsync_IPv6AddressInHostHeader_CorrectlyFormatted(string host, string hostHeader)
        {
            string ipv6Address = "http://" + host;
            bool connectionAccepted = false;

            if (UseVersion == HttpVersion30)
            {
                return;
            }

            using (HttpClientHandler probe = CreateHttpClientHandler())
            {
                if (!probe.SupportsProxy)
                {
                    return;
                }
            }

            await LoopbackServer.CreateClientAndServerAsync(async proxyUri =>
            {
                using (HttpClientHandler handler = CreateHttpClientHandler())
                using (HttpClient client = CreateHttpClient(handler))
                {
                    handler.Proxy = new WebProxy(proxyUri);
                    await IgnoreExceptions(client.GetAsync(ipv6Address));
                }
            }, server => server.AcceptConnectionAsync(async connection =>
            {
                connectionAccepted = true;
                List<string> headers = await connection.ReadRequestHeaderAndSendResponseAsync();
                Assert.Contains($"Host: {hostHeader}", headers);
            }));

            Assert.True(connectionAccepted);
        }

        public static IEnumerable<object[]> SecureAndNonSecure_IPBasedUri_MemberData() =>
            from address in new[] { IPAddress.Loopback, IPAddress.IPv6Loopback }
            from useSsl in BoolValues
                // we could not create SslStream in browser, [ActiveIssue("https://github.com/dotnet/runtime/issues/37669", TestPlatforms.Browser)]
            where PlatformDetection.IsNotBrowser || !useSsl
            select new object[] { address, useSsl };

        [ConditionalTheory]
        [MemberData(nameof(SecureAndNonSecure_IPBasedUri_MemberData))]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/86317", typeof(PlatformDetection), nameof(PlatformDetection.IsNodeJS))]
        public async Task GetAsync_SecureAndNonSecureIPBasedUri_CorrectlyFormatted(IPAddress address, bool useSsl)
        {
            if (useSsl && !PlatformDetection.IsTlsSupported)
            {
                // TLS is not supported on this platform
                return;
            }

            if (LoopbackServerFactory.Version >= HttpVersion20.Value)
            {
                // Host header is not supported on HTTP/2 and later.
                return;
            }

            var options = new LoopbackServer.Options { Address = address, UseSsl = useSsl };
            bool connectionAccepted = false;
            string host = "";

            await LoopbackServer.CreateClientAndServerAsync(async url =>
            {
                host = $"{url.Host}:{url.Port}";
                using (HttpClientHandler handler = CreateHttpClientHandler())
                using (HttpClient client = CreateHttpClient(handler))
                {
                    if (useSsl && PlatformDetection.IsNotBrowser)
                    {
                        // we could not create SslStream in browser, [ActiveIssue("https://github.com/dotnet/runtime/issues/37669", TestPlatforms.Browser)]
                        handler.ServerCertificateCustomValidationCallback = TestHelper.AllowAllCertificates;
                    }

                    await IgnoreExceptions(client.GetAsync(url));
                }
            }, server => server.AcceptConnectionAsync(async connection =>
            {
                connectionAccepted = true;
                List<string> headers = await connection.ReadRequestHeaderAndSendResponseAsync();
                Assert.Contains(headers, h => h.Equals($"Host: {host}", StringComparison.OrdinalIgnoreCase));
            }), options);

            Assert.True(connectionAccepted);
        }

        [Theory]
        [InlineData("WWW-Authenticate", "CustomAuth")]
        [InlineData("", "")] // RFC7235 requires servers to send this header with 401 but some servers don't.
        [SkipOnPlatform(TestPlatforms.Browser, "Credentials is not supported on Browser")]
        public async Task GetAsync_ServerNeedsNonStandardAuthAndSetCredential_StatusCodeUnauthorized(string authHeadrName, string authHeaderValue)
        {
            if ((IsWinHttpHandler && UseVersion >= HttpVersion20.Value) || IsWasiHttpHandler)
            {
                // WasiHttpHandler doesn't support Credentials.
                return;
            }

            await LoopbackServerFactory.CreateServerAsync(async (server, url) =>
            {
                HttpClientHandler handler = CreateHttpClientHandler();
                handler.Credentials = new NetworkCredential("unused", "PLACEHOLDER");
                using (HttpClient client = CreateHttpClient(handler))
                {
                    Task<HttpResponseMessage> getResponseTask = client.GetAsync(url);

                    Task<HttpRequestData> serverTask = server.AcceptConnectionSendResponseAndCloseAsync(HttpStatusCode.Unauthorized, additionalHeaders: string.IsNullOrEmpty(authHeadrName) ? null : new HttpHeaderData[] { new HttpHeaderData(authHeadrName, authHeaderValue) });

                    await TestHelper.WhenAllCompletedOrAnyFailed(getResponseTask, serverTask);
                    using (HttpResponseMessage response = await getResponseTask)
                    {
                        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
                    }
                }
            });
        }

        [Theory]
        [InlineData(":")]
        [InlineData("\x1234: \x5678")]
        [InlineData("nocolon")]
        [InlineData("no colon")]
        [InlineData("Content-Length      ")]
        [SkipOnPlatform(TestPlatforms.Browser, "Browser is relaxed about validating HTTP headers")]
        public async Task GetAsync_InvalidHeaderNameValue_ThrowsHttpRequestException(string invalidHeader)
        {
            if (UseVersion == HttpVersion30)
            {
                return;
            }

            await LoopbackServer.CreateClientAndServerAsync(async uri =>
            {
                using (HttpClient client = CreateHttpClient())
                {
                    await Assert.ThrowsAsync<HttpRequestException>(() => client.GetStringAsync(uri));
                }
            }, server => server.AcceptConnectionSendCustomResponseAndCloseAsync($"HTTP/1.1 200 OK\r\n{invalidHeader}\r\n{LoopbackServer.CorsHeaders}Content-Length: 11\r\n\r\nhello world"));
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/86317", typeof(PlatformDetection), nameof(PlatformDetection.IsNodeJS))]
        public async Task GetAsync_IncompleteData_ThrowsHttpRequestException(bool failDuringHeaders, bool getString)
        {
            if (IsWinHttpHandler)
            {
                return; // see https://github.com/dotnet/runtime/issues/30115#issuecomment-508330958
            }

            if (UseVersion != HttpVersion.Version11)
            {
                return;
            }

            if (PlatformDetection.IsBrowser && failDuringHeaders)
            {
                return; // chrome browser doesn't validate this
            }

            await LoopbackServer.CreateClientAndServerAsync(async uri =>
            {
                using (HttpClient client = CreateHttpClient())
                {
                    Task t = getString ? (Task)
                        client.GetStringAsync(uri) :
                        client.GetByteArrayAsync(uri);
                    await Assert.ThrowsAsync<HttpRequestException>(() => t);
                }
            }, server =>
                failDuringHeaders ?
                   server.AcceptConnectionSendCustomResponseAndCloseAsync($"HTTP/1.1 200 OK\r\n{LoopbackServer.CorsHeaders}Content-Length: 5\r\n") :
                   server.AcceptConnectionSendCustomResponseAndCloseAsync($"HTTP/1.1 200 OK\r\n{LoopbackServer.CorsHeaders}Content-Length: 5\r\n\r\nhe"));
        }

        [Fact]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/86317", typeof(PlatformDetection), nameof(PlatformDetection.IsNodeJS))]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/101115", typeof(PlatformDetection), nameof(PlatformDetection.IsFirefox))]
        public async Task PostAsync_ManyDifferentRequestHeaders_SentCorrectly()
        {
            if (IsWasiHttpHandler)
            {
                // wasi:http rejects hop-by-hop request headers such as Connection and Upgrade.
                return;
            }

            if (IsWinHttpHandler && UseVersion >= HttpVersion20.Value)
            {
                return;
            }

            const string content = "hello world";
            string authSafeValue = "QWxhZGRpbjpvcGVuIHNlc2FtZQ==";
            // Using examples from https://en.wikipedia.org/wiki/List_of_HTTP_header_fields#Request_fields
            // Exercises all exposed request.Headers and request.Content.Headers strongly-typed properties
            await LoopbackServerFactory.CreateClientAndServerAsync(async uri =>
            {
                using (HttpClient client = CreateHttpClient())
                {
                    byte[] contentArray = Encoding.ASCII.GetBytes(content);
                    var request = new HttpRequestMessage(HttpMethod.Post, uri) { Content = new ByteArrayContent(contentArray), Version = UseVersion };

                    request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/plain"));
                    if (PlatformDetection.IsNotBrowser)
                    {
                        request.Headers.AcceptCharset.Add(new StringWithQualityHeaderValue("utf-8"));
                        request.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue("gzip"));
                        request.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue("deflate"));
                        request.Headers.AcceptLanguage.Add(new StringWithQualityHeaderValue("en-US"));
                    }
                    request.Headers.Add("Accept-Datetime", "Thu, 31 May 2007 20:35:00 GMT");
                    request.Headers.Add("Access-Control-Request-Method", "GET");
                    request.Headers.Add("Access-Control-Request-Headers", "GET");
                    request.Headers.Add("Age", "12");
                    request.Headers.Authorization = new AuthenticationHeaderValue("Basic", authSafeValue);
                    request.Headers.CacheControl = new CacheControlHeaderValue() { NoCache = true };
                    request.Headers.Connection.Add("close");
                    request.Headers.Add("Cookie", "$Version=1; Skin=new");
                    request.Content.Headers.ContentLength = contentArray.Length;
                    if (PlatformDetection.IsMD5Supported)
                    {
                        request.Content.Headers.ContentMD5 = MD5.Create().ComputeHash(contentArray);
                    }
                    if (PlatformDetection.IsNotBrowser)
                    {
                        request.Headers.Expect.Add(new NameValueWithParametersHeaderValue("100-continue"));
                    }
                    request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/x-www-form-urlencoded");
                    request.Headers.Date = DateTimeOffset.Parse("Tue, 15 Nov 1994 08:12:31 GMT");
                    request.Headers.Add("Forwarded", "for=192.0.2.60;proto=http;by=203.0.113.43");
                    request.Headers.Add("From", "User Name <user@example.com>");
                    request.Headers.Host = "en.wikipedia.org:8080";
                    request.Headers.IfMatch.Add(new EntityTagHeaderValue("\"37060cd8c284d8af7ad3082f209582d\""));
                    request.Headers.IfModifiedSince = DateTimeOffset.Parse("Sat, 29 Oct 1994 19:43:31 GMT");
                    request.Headers.IfNoneMatch.Add(new EntityTagHeaderValue("\"737060cd8c284d8af7ad3082f209582d\""));
                    request.Headers.IfRange = new RangeConditionHeaderValue(DateTimeOffset.Parse("Wed, 21 Oct 2015 07:28:00 GMT"));
                    request.Headers.IfUnmodifiedSince = DateTimeOffset.Parse("Sat, 29 Oct 1994 19:43:31 GMT");
                    request.Headers.MaxForwards = 10;
                    request.Headers.Add("Origin", "http://www.example-social-network.com");
                    request.Headers.Pragma.Add(new NameValueHeaderValue("no-cache"));
                    request.Headers.ProxyAuthorization = new AuthenticationHeaderValue("Basic", authSafeValue);
                    request.Headers.Range = new RangeHeaderValue(500, 999);
                    request.Headers.Referrer = new Uri("http://en.wikipedia.org/wiki/Main_Page");
                    request.Headers.TE.Add(new TransferCodingWithQualityHeaderValue("trailers"));
                    request.Headers.TE.Add(new TransferCodingWithQualityHeaderValue("deflate"));
                    if (PlatformDetection.IsNotNodeJS)
                    {
                        request.Headers.Trailer.Add("MyTrailer");
                        request.Headers.TransferEncoding.Add(new TransferCodingHeaderValue("chunked"));
                    }
                    if (PlatformDetection.IsNotBrowser)
                    {
                        request.Headers.UserAgent.Add(new ProductInfoHeaderValue(new ProductHeaderValue("Mozilla", "5.0")));
                        request.Headers.Upgrade.Add(new ProductHeaderValue("HTTPS", "1.3"));
                        request.Headers.Upgrade.Add(new ProductHeaderValue("IRC", "6.9"));
                        request.Headers.Upgrade.Add(new ProductHeaderValue("RTA", "x11"));
                        request.Headers.Upgrade.Add(new ProductHeaderValue("websocket"));
                    }
                    request.Headers.Via.Add(new ViaHeaderValue("1.0", "fred"));
                    request.Headers.Via.Add(new ViaHeaderValue("1.1", "example.com", null, "(Apache/1.1)"));
                    request.Headers.Warning.Add(new WarningHeaderValue(199, "-", "\"Miscellaneous warning\""));
                    request.Headers.Add("X-Requested-With", "XMLHttpRequest");
                    request.Headers.Add("DNT", "1 (Do Not Track Enabled)");
                    request.Headers.Add("X-Forwarded-For", "client1");
                    if (PlatformDetection.IsNotNodeJS)
                    {
                        request.Headers.Add("X-Forwarded-For", "proxy1");
                        request.Headers.Add("X-Forwarded-For", "proxy2");
                    }
                    request.Headers.Add("X-Forwarded-Host", "en.wikipedia.org:8080");
                    request.Headers.Add("X-Forwarded-Proto", "https");
                    request.Headers.Add("Front-End-Https", "https");
                    request.Headers.Add("X-Http-Method-Override", "DELETE");
                    request.Headers.Add("X-ATT-DeviceId", "GT-P7320/P7320XXLPG");
                    request.Headers.Add("X-Wap-Profile", "http://wap.samsungmobile.com/uaprof/SGH-I777.xml");
                    request.Headers.Add("Proxy-Connection", "keep-alive");
                    request.Headers.Add("X-UIDH", "...");
                    request.Headers.Add("X-Csrf-Token", "i8XNjC4b8KVok4uw5RftR38Wgp2BFwql");
                    request.Headers.Add("X-Request-ID", "f058ebd6-02f7-4d3f-942e-904344e8cde5");
                    if (PlatformDetection.IsNotNodeJS)
                    {
                        request.Headers.Add("X-Request-ID", "f058ebd6-02f7-4d3f-942e-904344e8cde5");
                    }
                    request.Headers.Add("X-Empty", "");
                    request.Headers.Add("X-Null", (string)null);
                    request.Headers.Add("X-Underscore_Name", "X-Underscore_Name");
                    request.Headers.Add("X-End", "End");

                    (await client.SendAsync(TestAsync, request, HttpCompletionOption.ResponseHeadersRead)).Dispose();
                }
            }, async server =>
            {
                {
                    HttpRequestData requestData = await server.HandleRequestAsync(HttpStatusCode.OK);

                    var headersSet = requestData.Headers;

                    Assert.Equal(content, Encoding.ASCII.GetString(requestData.Body));

                    if (PlatformDetection.IsNotBrowser)
                    {
                        Assert.Equal("utf-8", requestData.GetSingleHeaderValue("Accept-Charset"));
                        Assert.Equal("gzip, deflate", requestData.GetSingleHeaderValue("Accept-Encoding"));
                        Assert.Equal("en-US", requestData.GetSingleHeaderValue("Accept-Language"));
                        Assert.Equal("Thu, 31 May 2007 20:35:00 GMT", requestData.GetSingleHeaderValue("Accept-Datetime"));
                        Assert.Equal("GET", requestData.GetSingleHeaderValue("Access-Control-Request-Method"));
                        Assert.Equal("GET", requestData.GetSingleHeaderValue("Access-Control-Request-Headers"));
                    }
                    Assert.Equal("12", requestData.GetSingleHeaderValue("Age"));
                    Assert.Equal($"Basic {authSafeValue}", requestData.GetSingleHeaderValue("Authorization"));
                    Assert.Equal("no-cache", requestData.GetSingleHeaderValue("Cache-Control"));
                    if (PlatformDetection.IsNotBrowser)
                    {
                        Assert.Equal("$Version=1; Skin=new", requestData.GetSingleHeaderValue("Cookie"));
                        Assert.Equal("Tue, 15 Nov 1994 08:12:31 GMT", requestData.GetSingleHeaderValue("Date"));
                        Assert.Equal("100-continue", requestData.GetSingleHeaderValue("Expect"));
                        Assert.Equal("http://www.example-social-network.com", requestData.GetSingleHeaderValue("Origin"));
                        Assert.Equal($"Basic {authSafeValue}", requestData.GetSingleHeaderValue("Proxy-Authorization"));
                        Assert.Equal("Mozilla/5.0", requestData.GetSingleHeaderValue("User-Agent"));
                        Assert.Equal("http://en.wikipedia.org/wiki/Main_Page", requestData.GetSingleHeaderValue("Referer"));
                        if (PlatformDetection.IsNotNodeJS)
                        {
                            Assert.Equal("MyTrailer", requestData.GetSingleHeaderValue("Trailer"));
                        }
                        Assert.Equal("1.0 fred, 1.1 example.com (Apache/1.1)", requestData.GetSingleHeaderValue("Via"));
                        Assert.Equal("1 (Do Not Track Enabled)", requestData.GetSingleHeaderValue("DNT"));
                    }
                    Assert.Equal("for=192.0.2.60;proto=http;by=203.0.113.43", requestData.GetSingleHeaderValue("Forwarded"));
                    Assert.Equal("User Name <user@example.com>", requestData.GetSingleHeaderValue("From"));
                    Assert.Equal("\"37060cd8c284d8af7ad3082f209582d\"", requestData.GetSingleHeaderValue("If-Match"));
                    Assert.Equal("Sat, 29 Oct 1994 19:43:31 GMT", requestData.GetSingleHeaderValue("If-Modified-Since"));
                    Assert.Equal("\"737060cd8c284d8af7ad3082f209582d\"", requestData.GetSingleHeaderValue("If-None-Match"));
                    Assert.Equal("Wed, 21 Oct 2015 07:28:00 GMT", requestData.GetSingleHeaderValue("If-Range"));
                    Assert.Equal("Sat, 29 Oct 1994 19:43:31 GMT", requestData.GetSingleHeaderValue("If-Unmodified-Since"));
                    Assert.Equal("10", requestData.GetSingleHeaderValue("Max-Forwards"));
                    Assert.Equal("no-cache", requestData.GetSingleHeaderValue("Pragma"));
                    Assert.Equal("bytes=500-999", requestData.GetSingleHeaderValue("Range"));
                    Assert.Equal("199 - \"Miscellaneous warning\"", requestData.GetSingleHeaderValue("Warning"));
                    Assert.Equal("XMLHttpRequest", requestData.GetSingleHeaderValue("X-Requested-With"));
                    if (PlatformDetection.IsNotNodeJS)
                    {
                        Assert.Equal("client1, proxy1, proxy2", requestData.GetSingleHeaderValue("X-Forwarded-For"));
                    }
                    else
                    {
                        // node-fetch polyfill doesn't support combining multiple header values
                        Assert.Equal("client1", requestData.GetSingleHeaderValue("X-Forwarded-For"));
                    }
                    Assert.Equal("en.wikipedia.org:8080", requestData.GetSingleHeaderValue("X-Forwarded-Host"));
                    Assert.Equal("https", requestData.GetSingleHeaderValue("X-Forwarded-Proto"));
                    Assert.Equal("https", requestData.GetSingleHeaderValue("Front-End-Https"));
                    Assert.Equal("DELETE", requestData.GetSingleHeaderValue("X-Http-Method-Override"));
                    Assert.Equal("GT-P7320/P7320XXLPG", requestData.GetSingleHeaderValue("X-ATT-DeviceId"));
                    Assert.Equal("http://wap.samsungmobile.com/uaprof/SGH-I777.xml", requestData.GetSingleHeaderValue("X-Wap-Profile"));
                    Assert.Equal("...", requestData.GetSingleHeaderValue("X-UIDH"));
                    Assert.Equal("i8XNjC4b8KVok4uw5RftR38Wgp2BFwql", requestData.GetSingleHeaderValue("X-Csrf-Token"));
                    if (PlatformDetection.IsNotNodeJS)
                    {
                        Assert.Equal("f058ebd6-02f7-4d3f-942e-904344e8cde5, f058ebd6-02f7-4d3f-942e-904344e8cde5", requestData.GetSingleHeaderValue("X-Request-ID"));
                    }
                    else
                    {
                        // node-fetch polyfill doesn't support combining multiple header values
                        Assert.Equal("f058ebd6-02f7-4d3f-942e-904344e8cde5", requestData.GetSingleHeaderValue("X-Request-ID"));
                    }
                    Assert.Equal("", requestData.GetSingleHeaderValue("X-Null"));
                    Assert.Equal("", requestData.GetSingleHeaderValue("X-Empty"));
                    Assert.Equal("X-Underscore_Name", requestData.GetSingleHeaderValue("X-Underscore_Name"));
                    Assert.Equal("End", requestData.GetSingleHeaderValue("X-End"));

                    if (LoopbackServerFactory.Version >= HttpVersion20.Value)
                    {
                        // HTTP/2 and later forbids certain headers or values.
                        Assert.Equal("trailers", requestData.GetSingleHeaderValue("TE"));
                        Assert.Equal(0, requestData.GetHeaderValueCount("Upgrade"));
                        Assert.Equal(0, requestData.GetHeaderValueCount("Proxy-Connection"));
                        Assert.Equal(0, requestData.GetHeaderValueCount("Host"));
                        Assert.Equal(0, requestData.GetHeaderValueCount("Connection"));
                        Assert.Equal(0, requestData.GetHeaderValueCount("Transfer-Encoding"));
                    }
                    else if (PlatformDetection.IsNotBrowser)
                    {
                        // Verify HTTP/1.x headers
                        Assert.Equal("close", requestData.GetSingleHeaderValue("Connection"), StringComparer.OrdinalIgnoreCase); // NetFxHandler uses "Close" vs "close"
                        Assert.Equal("en.wikipedia.org:8080", requestData.GetSingleHeaderValue("Host"));
                        Assert.Equal("trailers, deflate", requestData.GetSingleHeaderValue("TE"));
                        Assert.Equal("HTTPS/1.3, IRC/6.9, RTA/x11, websocket", requestData.GetSingleHeaderValue("Upgrade"));
                        Assert.Equal("keep-alive", requestData.GetSingleHeaderValue("Proxy-Connection"));
                    }
                }
            });
        }

        [Fact]
        public async Task PostAsync_ContentWrittenWithBeginEndWrite_ServerReceivesBody()
        {
            byte[] body = Encoding.ASCII.GetBytes("Hello from BeginWrite/EndWrite");

            await LoopbackServerFactory.CreateClientAndServerAsync(async uri =>
            {
                using HttpClient client = CreateHttpClient();
                using var request = new HttpRequestMessage(HttpMethod.Post, uri) { Version = UseVersion, Content = new BeginEndWriteContent(body) };
                using HttpResponseMessage response = await client.SendAsync(TestAsync, request);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }, async server =>
            {
                HttpRequestData requestData = await server.HandleRequestAsync(HttpStatusCode.OK);
                Assert.Equal(body, requestData.Body);
            });
        }

        private sealed class BeginEndWriteContent : HttpContent
        {
            private readonly byte[] _data;

            public BeginEndWriteContent(byte[] data) => _data = data;

            protected override Task SerializeToStreamAsync(Stream stream, TransportContext context) =>
                Task.Factory.FromAsync(stream.BeginWrite, stream.EndWrite, _data, 0, _data.Length, null);

#if !NETFRAMEWORK
            protected override void SerializeToStream(Stream stream, TransportContext context, CancellationToken cancellationToken) =>
                stream.EndWrite(stream.BeginWrite(_data, 0, _data.Length, null, null));
#endif

            protected override bool TryComputeLength(out long length)
            {
                length = _data.Length;
                return true;
            }
        }

        public static IEnumerable<object[]> GetAsync_ManyDifferentResponseHeaders_ParsedCorrectly_MemberData() =>
            from newline in new[] { "\n", "\r\n" }
            from fold in new[] { "", newline + " ", newline + "\t", newline + "    " }
            from dribble in new[] { false, true }
            select new object[] { newline, fold, dribble };

        [Theory]
        [MemberData(nameof(GetAsync_ManyDifferentResponseHeaders_ParsedCorrectly_MemberData))]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/82880", typeof(PlatformDetection), nameof(PlatformDetection.IsNodeJS))]
        public async Task GetAsync_ManyDifferentResponseHeaders_ParsedCorrectly(string newline, string fold, bool dribble)
        {
            if (IsWasiHttpHandler)
            {
                // The wasi:http host parses responses: it strips hop-by-hop headers and rejects obsolete line folding.
                return;
            }

            if (LoopbackServerFactory.Version >= HttpVersion20.Value)
            {
                // Folding is not supported on HTTP/2 and later.
                return;
            }

            // Using examples from https://en.wikipedia.org/wiki/List_of_HTTP_header_fields#Response_fields
            // Exercises all exposed response.Headers and response.Content.Headers strongly-typed properties
            await LoopbackServer.CreateClientAndServerAsync(async uri =>
            {
                using (HttpClient client = CreateHttpClient())
                using (HttpResponseMessage resp = await client.GetAsync(uri))
                {
                    Assert.Equal("1.1", resp.Version.ToString());
                    Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                    if (PlatformDetection.IsNotBrowser)
                    {
                        Assert.Contains("*", resp.Headers.GetValues("Access-Control-Allow-Origin"));
                    }
                    Assert.Contains("text/example;charset=utf-8", resp.Headers.GetValues("Accept-Patch"));
                    Assert.Contains("bytes", resp.Headers.AcceptRanges);
                    Assert.Equal(TimeSpan.FromSeconds(12), resp.Headers.Age.GetValueOrDefault());
                    Assert.Contains("Bearer 63123a47139a49829bcd8d03005ca9d7", resp.Headers.GetValues("Authorization"));
                    Assert.Contains("GET", resp.Content.Headers.Allow);
                    Assert.Contains("HEAD", resp.Content.Headers.Allow);
                    Assert.Contains("http/1.1=\"http2.example.com:8001\"; ma=7200", resp.Headers.GetValues("Alt-Svc"));
                    Assert.Equal(TimeSpan.FromSeconds(3600), resp.Headers.CacheControl.MaxAge.GetValueOrDefault());
                    Assert.Contains("close", resp.Headers.Connection);
                    Assert.True(resp.Headers.ConnectionClose.GetValueOrDefault());
                    Assert.Equal("attachment", resp.Content.Headers.ContentDisposition.DispositionType);
#if NETFRAMEWORK
                    Assert.Equal("\"fname.ext\"", resp.Content.Headers.ContentDisposition.FileName);
#else
                    Assert.Equal("fname.ext", resp.Content.Headers.ContentDisposition.FileName);
#endif
                    Assert.Contains("gzip", resp.Content.Headers.ContentEncoding);
                    Assert.Contains("da", resp.Content.Headers.ContentLanguage);
                    Assert.Equal(new Uri("/index.htm", UriKind.Relative), resp.Content.Headers.ContentLocation);
                    if (PlatformDetection.IsNotBrowser)
                    {
                        Assert.Equal(Convert.FromBase64String("Q2hlY2sgSW50ZWdyaXR5IQ=="), resp.Content.Headers.ContentMD5);
                    }
                    Assert.Equal("bytes", resp.Content.Headers.ContentRange.Unit);
                    Assert.Equal(21010, resp.Content.Headers.ContentRange.From.GetValueOrDefault());
                    Assert.Equal(47021, resp.Content.Headers.ContentRange.To.GetValueOrDefault());
                    Assert.Equal(47022, resp.Content.Headers.ContentRange.Length.GetValueOrDefault());
                    Assert.Equal("text/html", resp.Content.Headers.ContentType.MediaType);
                    Assert.Equal("utf-8", resp.Content.Headers.ContentType.CharSet);
                    Assert.Equal(DateTimeOffset.Parse("Tue, 15 Nov 1994 08:12:31 GMT"), resp.Headers.Date.GetValueOrDefault());
                    Assert.Equal("\"737060cd8c284d8af7ad3082f209582d\"", resp.Headers.ETag.Tag);
                    Assert.Equal(DateTimeOffset.Parse("Thu, 01 Dec 1994 16:00:00 GMT"), resp.Content.Headers.Expires.GetValueOrDefault());
                    Assert.Equal(DateTimeOffset.Parse("Tue, 15 Nov 1994 12:45:26 GMT"), resp.Content.Headers.LastModified.GetValueOrDefault());
                    Assert.Contains("</feed>; rel=\"alternate\"", resp.Headers.GetValues("Link"));
                    Assert.Equal(new Uri("http://www.w3.org/pub/WWW/People.html"), resp.Headers.Location);
                    Assert.Contains("CP=\"This is not a P3P policy!\"", resp.Headers.GetValues("P3P"));
                    Assert.Contains(new NameValueHeaderValue("no-cache"), resp.Headers.Pragma);
                    Assert.Contains(new AuthenticationHeaderValue("basic"), resp.Headers.ProxyAuthenticate);
                    Assert.Contains("max-age=2592000; pin-sha256=\"E9CZ9INDbd+2eRQozYqqbQ2yXLVKB9+xcprMF+44U1g=\"", resp.Headers.GetValues("Public-Key-Pins"));
                    Assert.Equal(TimeSpan.FromSeconds(120), resp.Headers.RetryAfter.Delta.GetValueOrDefault());
                    Assert.Contains(new ProductInfoHeaderValue("Apache", "2.4.1"), resp.Headers.Server);

                    if (PlatformDetection.IsNotBrowser)
                    {
                        Assert.Contains("UserID=JohnDoe; Max-Age=3600; Version=1", resp.Headers.GetValues("Set-Cookie"));
                    }
                    Assert.Contains("max-age=16070400; includeSubDomains", resp.Headers.GetValues("Strict-Transport-Security"));
                    Assert.Contains("Max-Forwards", resp.Headers.Trailer);
                    Assert.Contains("?", resp.Headers.GetValues("Tk"));
                    Assert.Contains(new ProductHeaderValue("HTTPS", "1.3"), resp.Headers.Upgrade);
                    Assert.Contains(new ProductHeaderValue("IRC", "6.9"), resp.Headers.Upgrade);
                    Assert.Contains(new ProductHeaderValue("websocket"), resp.Headers.Upgrade);
                    Assert.Contains("Accept-Language", resp.Headers.Vary);
                    Assert.Contains(new ViaHeaderValue("1.0", "fred"), resp.Headers.Via);
                    Assert.Contains(new ViaHeaderValue("1.1", "example.com", null, "(Apache/1.1)"), resp.Headers.Via);
                    Assert.Contains(new WarningHeaderValue(199, "-", "\"Miscellaneous warning\"", DateTimeOffset.Parse("Wed, 21 Oct 2015 07:28:00 GMT")), resp.Headers.Warning);
                    Assert.Contains(new AuthenticationHeaderValue("Basic"), resp.Headers.WwwAuthenticate);
                    Assert.Contains("deny", resp.Headers.GetValues("X-Frame-Options"), StringComparer.OrdinalIgnoreCase);
                    Assert.Contains("default-src 'self'", resp.Headers.GetValues("X-WebKit-CSP"));
                    Assert.Contains("5; url=http://www.w3.org/pub/WWW/People.html", resp.Headers.GetValues("Refresh"));
                    Assert.Contains("200 OK", resp.Headers.GetValues("Status"));
                    Assert.Contains("<origin>[, <origin>]*", resp.Headers.GetValues("Timing-Allow-Origin"));
                    Assert.Contains("42.666", resp.Headers.GetValues("X-Content-Duration"));
                    Assert.Contains("nosniff", resp.Headers.GetValues("X-Content-Type-Options"));
                    Assert.Contains("PHP/5.4.0", resp.Headers.GetValues("X-Powered-By"));
                    Assert.Contains("f058ebd6-02f7-4d3f-942e-904344e8cde5", resp.Headers.GetValues("X-Request-ID"));
                    Assert.Contains("IE=EmulateIE7", resp.Headers.GetValues("X-UA-Compatible"));
                    Assert.Contains("1; mode=block", resp.Headers.GetValues("X-XSS-Protection"));
                }
            }, server => server.AcceptConnectionSendCustomResponseAndCloseAsync(
                $"HTTP/1.1 200 OK{newline}" +
                $"Access-Control-Allow-Origin:{fold} *{newline}" +
                $"Access-Control-Expose-Headers:{fold} *{newline}" +
                $"Accept-Patch:{fold} text/example;charset=utf-8{newline}" +
                $"Accept-Ranges:{fold} bytes{newline}" +
                $"Age: {fold}12{newline}" +
                // [SuppressMessage("Microsoft.Security", "CS002:SecretInNextLine", Justification="Suppression approved. Unit test dummy authorization.")]
                $"Authorization: Bearer 63123a47139a49829bcd8d03005ca9d7{newline}" +
                $"Allow: {fold}GET, HEAD{newline}" +
                $"Alt-Svc:{fold} http/1.1=\"http2.example.com:8001\"; ma=7200{newline}" +
                $"Cache-Control: {fold}max-age=3600{newline}" +
                $"Connection:{fold} close{newline}" +
                $"Content-Disposition: {fold}attachment;{fold} filename=\"fname.ext\"{newline}" +
                $"Content-Encoding: {fold}gzip{newline}" +
                $"Content-Language:{fold} da{newline}" +
                $"Content-Location: {fold}/index.htm{newline}" +
                $"Content-MD5:{fold} Q2hlY2sgSW50ZWdyaXR5IQ=={newline}" +
                $"Content-Range: {fold}bytes {fold}21010-47021/47022{newline}" +
                $"Content-Type: text/html;{fold} charset=utf-8{newline}" +
                $"Date: Tue, 15 Nov 1994{fold} 08:12:31 GMT{newline}" +
                $"ETag: {fold}\"737060cd8c284d8af7ad3082f209582d\"{newline}" +
                $"Expires: Thu,{fold} 01 Dec 1994 16:00:00 GMT{newline}" +
                $"Last-Modified:{fold} Tue, 15 Nov 1994 12:45:26 GMT{newline}" +
                $"Link:{fold} </feed>; rel=\"alternate\"{newline}" +
                $"Location:{fold} http://www.w3.org/pub/WWW/People.html{newline}" +
                $"P3P: {fold}CP=\"This is not a P3P policy!\"{newline}" +
                $"Pragma: {fold}no-cache{newline}" +
                $"Proxy-Authenticate:{fold} Basic{newline}" +
                $"Public-Key-Pins:{fold} max-age=2592000; pin-sha256=\"E9CZ9INDbd+2eRQozYqqbQ2yXLVKB9+xcprMF+44U1g=\"{newline}" +
                $"Retry-After: {fold}120{newline}" +
                $"Server: {fold}Apache/2.4.1{fold} (Unix){newline}" +
                $"Set-Cookie: {fold}UserID=JohnDoe; Max-Age=3600; Version=1{newline}" +
                $"Strict-Transport-Security: {fold}max-age=16070400; includeSubDomains{newline}" +
                $"Trailer: {fold}Max-Forwards{newline}" +
                $"Tk: {fold}?{newline}" +
                $"Upgrade: HTTPS/1.3,{fold} IRC/6.9,{fold} RTA/x11, {fold}websocket{newline}" +
                $"Vary:{fold} Accept-Language{newline}" +
                $"Via:{fold} 1.0 fred, 1.1 example.com{fold} (Apache/1.1){newline}" +
                $"Warning:{fold} 199 - \"Miscellaneous warning\" \"Wed, 21 Oct 2015 07:28:00 GMT\"{newline}" +
                $"WWW-Authenticate: {fold}Basic{newline}" +
                $"X-Frame-Options: {fold}deny{newline}" +
                $"X-WebKit-CSP: default-src 'self'{newline}" +
                $"Refresh: {fold}5; url=http://www.w3.org/pub/WWW/People.html{newline}" +
                $"Server-Timing: serveroperat{fold}ion;dur=1.23{newline}" +
                $"Status: {fold}200 OK{newline}" +
                $"Timing-Allow-Origin: {fold}<origin>[, <origin>]*{newline}" +
                $"Upgrade-Insecure-Requests:{fold} 1{newline}" +
                $"X-Content-Duration:{fold} 42.666{newline}" +
                $"X-Content-Type-Options: {fold}nosniff{newline}" +
                $"X-Powered-By: {fold}PHP/5.4.0{newline}" +
                $"X-Request-ID:{fold} f058ebd6-02f7-4d3f-942e-904344e8cde5{newline}" +
                $"X-UA-Compatible: {fold}IE=EmulateIE7{newline}" +
                $"X-XSS-Protection:{fold} 1; mode=block{newline}" +
                $"{newline}"),
                dribble ? new LoopbackServer.Options { StreamWrapper = s => new DribbleStream(s) } : null);
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.Browser, "TypeError: Failed to fetch on a Browser")]
        public async Task GetAsync_NonTraditionalChunkSizes_Accepted()
        {
            if (LoopbackServerFactory.Version >= HttpVersion20.Value)
            {
                // Chunking is not supported on HTTP/2 and later.
                return;
            }

            await LoopbackServer.CreateServerAsync(async (server, url) =>
            {
                using (HttpClient client = CreateHttpClient())
                {
                    Task<HttpResponseMessage> getResponseTask = client.GetAsync(url);
                    await TestHelper.WhenAllCompletedOrAnyFailed(
                        getResponseTask,
                        server.AcceptConnectionSendCustomResponseAndCloseAsync(
                            "HTTP/1.1 200 OK\r\n" +
                            "Connection: close\r\n" +
                            LoopbackServer.CorsHeaders +
                            "Transfer-Encoding: chunked\r\n" +
                            "\r\n" +
                            "4    \r\n" + // whitespace after size
                            "data\r\n" +
                            "5;somekey=somevalue\r\n" + // chunk extension
                            "hello\r\n" +
                            "7\t ;chunkextension\r\n" + // tabs/spaces then chunk extension
                            "netcore\r\n" +
                            "0\r\n" +
                            "\r\n"));

                    using (HttpResponseMessage response = await getResponseTask)
                    {
                        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                        string data = await response.Content.ReadAsStringAsync();
                        Assert.Contains("data", data);
                        Assert.Contains("hello", data);
                        Assert.Contains("netcore", data);
                        Assert.DoesNotContain("somekey", data);
                        Assert.DoesNotContain("somevalue", data);
                        Assert.DoesNotContain("chunkextension", data);
                    }
                }
            });
        }

        [Theory]
        [InlineData("")] // missing size
        [InlineData("    ")] // missing size
        [InlineData("10000000000000000")] // overflowing size
        [InlineData("xyz")] // non-hex
        [InlineData("7gibberish")] // valid size then gibberish
        [InlineData("7\v\f")] // unacceptable whitespace
        [ActiveIssue("https://github.com/dotnet/runtime/issues/86317", typeof(PlatformDetection), nameof(PlatformDetection.IsNodeJS))]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/101115", typeof(PlatformDetection), nameof(PlatformDetection.IsFirefox))]
        public async Task GetAsync_InvalidChunkSize_ThrowsHttpRequestException(string chunkSize)
        {
            if (UseVersion != HttpVersion.Version11)
            {
                return;
            }

            await LoopbackServer.CreateServerAsync(async (server, url) =>
            {
                using (HttpClient client = CreateHttpClient())
                {
                    string partialResponse = "HTTP/1.1 200 OK\r\n" +
                        LoopbackServer.CorsHeaders +
                        "Transfer-Encoding: chunked\r\n" +
                        "\r\n" +
                        $"{chunkSize}\r\n";

                    var tcs = new TaskCompletionSource<bool>();
                    Task serverTask = server.AcceptConnectionAsync(async connection =>
                        {
                            await connection.ReadRequestHeaderAndSendCustomResponseAsync(partialResponse);
                            await tcs.Task;
                        });

                    await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(url));
                    tcs.SetResult(true);
                    await serverTask;
                }
            });
        }

        [Fact]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/86317", typeof(PlatformDetection), nameof(PlatformDetection.IsNodeJS))]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/101115", typeof(PlatformDetection), nameof(PlatformDetection.IsFirefox))]
        public async Task GetAsync_InvalidChunkTerminator_ThrowsHttpRequestException()
        {
            if (UseVersion != HttpVersion.Version11)
            {
                return;
            }

            await LoopbackServer.CreateClientAndServerAsync(async url =>
            {
                using (HttpClient client = CreateHttpClient())
                {
                    await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(url));
                }
            }, server => server.AcceptConnectionSendCustomResponseAndCloseAsync(
                "HTTP/1.1 200 OK\r\n" +
                "Connection: close\r\n" +
                LoopbackServer.CorsHeaders +
                "Transfer-Encoding: chunked\r\n" +
                "\r\n" +
                "5\r\n" +
                "hello" + // missing \r\n terminator
                          //"5\r\n" +
                          //"world" + // missing \r\n terminator
                "0\r\n" +
                "\r\n"));
        }

        [Fact]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/86317", typeof(PlatformDetection), nameof(PlatformDetection.IsNodeJS))]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/101115", typeof(PlatformDetection), nameof(PlatformDetection.IsFirefox))]
        public async Task GetAsync_InfiniteChunkSize_ThrowsHttpRequestException()
        {
            if (UseVersion != HttpVersion.Version11)
            {
                return;
            }

            await LoopbackServer.CreateServerAsync(async (server, url) =>
            {
                using (HttpClient client = CreateHttpClient())
                {
                    client.Timeout = Timeout.InfiniteTimeSpan;

                    var cts = new CancellationTokenSource();
                    var tcs = new TaskCompletionSource<bool>();
                    Task serverTask = server.AcceptConnectionAsync(async connection =>
                    {
                        await connection.ReadRequestHeaderAndSendCustomResponseAsync("HTTP/1.1 200 OK\r\n" + LoopbackServer.CorsHeaders + "Transfer-Encoding: chunked\r\n\r\n");

                        await IgnoreExceptions(async () =>
                        {
                            while (!cts.IsCancellationRequested) // infinite to make sure implementation doesn't OOM
                            {
                                await connection.WriteStringAsync(new string(' ', 10000));
                                await Task.Delay(1);
                            }
                        });
                    });

                    await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(url));
                    cts.Cancel();
                    await serverTask;
                }
            });
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.Browser, "CORS is required on Browser")]
        public async Task SendAsync_TransferEncodingSetButNoRequestContent_Throws()
        {
            var req = new HttpRequestMessage(HttpMethod.Post, "http://bing.com") { Version = UseVersion };
            req.Headers.TransferEncodingChunked = true;
            using (HttpClient c = CreateHttpClient())
            {
                HttpRequestException error = await Assert.ThrowsAsync<HttpRequestException>(() => c.SendAsync(TestAsync, req));
                Assert.IsType<InvalidOperationException>(error.InnerException);
            }
        }

        [OuterLoop("Slow response")]
        [Fact]
        [SkipOnPlatform(TestPlatforms.Browser, "This is blocking forever on Browser, there is infinite default timeout")]
        public async Task SendAsync_ReadFromSlowStreamingServer_PartialDataReturned()
        {
            if (UseVersion != HttpVersion.Version11)
            {
                return;
            }

            await LoopbackServer.CreateServerAsync(async (server, url) =>
            {
                using (HttpClient client = CreateHttpClient())
                {
                    Task<HttpResponseMessage> getResponse = client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);

                    await server.AcceptConnectionAsync(async connection =>
                    {
                        HttpRequestData requestData = await connection.ReadRequestDataAsync();
#if TARGET_BROWSER
                        await connection.HandleCORSPreFlight(requestData);
#endif
                        await connection.WriteStringAsync(
                            "HTTP/1.1 200 OK\r\n" +
                            $"Date: {DateTimeOffset.UtcNow:R}\r\n" +
                            LoopbackServer.CorsHeaders +
                            "Content-Length: 16000\r\n" +
                            "\r\n" +
                            "less than 16000 bytes");

                        using (HttpResponseMessage response = await getResponse)
                        {
                            var buffer = new byte[8000];
                            using (Stream clientStream = await response.Content.ReadAsStreamAsync(TestAsync))
                            {
                                int bytesRead = await clientStream.ReadAsync(buffer, 0, buffer.Length);
                                _output.WriteLine($"Bytes read from stream: {bytesRead}");
                                Assert.True(bytesRead < buffer.Length, "bytesRead should be less than buffer.Length");
                            }
                        }
                    });
                }
            });
        }

        [Theory]
        [InlineData(true, true, true)]
        [InlineData(true, true, false)]
        [InlineData(true, false, false)]
        [InlineData(false, true, false)]
        [InlineData(false, false, false)]
        [InlineData(null, false, false)]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/65429", typeof(PlatformDetection), nameof(PlatformDetection.IsNodeJS))]
        public async Task ReadAsStreamAsync_HandlerProducesWellBehavedResponseStream(bool? chunked, bool enableWasmStreaming, bool slowChunks)
        {
            if (IsWinHttpHandler && UseVersion >= HttpVersion20.Value)
            {
                return;
            }

            if (LoopbackServerFactory.Version >= HttpVersion20.Value && chunked == true)
            {
                // Chunking is not supported on HTTP/2 and later.
                return;
            }

            if (enableWasmStreaming && !PlatformDetection.IsChromium)
            {
                // enableWasmStreaming makes only sense on Chrome
                return;
            }

            var tcs = new TaskCompletionSource<bool>();
            await LoopbackServerFactory.CreateClientAndServerAsync(async uri =>
            {
                var request = new HttpRequestMessage(HttpMethod.Get, uri) { Version = UseVersion };
                if (PlatformDetection.IsBrowser)
                {
#if !NETFRAMEWORK
                    request.Options.Set(new HttpRequestOptionsKey<bool>("WebAssemblyEnableStreamingResponse"), enableWasmStreaming);
#endif
                }

                using (var client = new HttpMessageInvoker(CreateHttpClientHandler()))
                using (HttpResponseMessage response = await client.SendAsync(TestAsync, request, CancellationToken.None))
                {
                    using (Stream responseStream = await response.Content.ReadAsStreamAsync(TestAsync))
                    {
                        Assert.Same(responseStream, await response.Content.ReadAsStreamAsync(TestAsync));

                        // Boolean properties returning correct values
                        Assert.True(responseStream.CanRead);
                        Assert.False(responseStream.CanWrite);
                        Assert.Equal(PlatformDetection.IsBrowser && !enableWasmStreaming, responseStream.CanSeek);

                        // Not supported operations
                        await Assert.ThrowsAsync<NotSupportedException>(async () => await Task.Factory.FromAsync(responseStream.BeginWrite, responseStream.EndWrite, new byte[1], 0, 1, null));
                        if (!responseStream.CanSeek)
                        {
                            Assert.Throws<NotSupportedException>(() => responseStream.Length);
                            Assert.Throws<NotSupportedException>(() => responseStream.Position);
                            Assert.Throws<NotSupportedException>(() => responseStream.Position = 0);
                            Assert.Throws<NotSupportedException>(() => responseStream.Seek(0, SeekOrigin.Begin));
                        }
                        Assert.Throws<NotSupportedException>(() => responseStream.SetLength(0));
                        Assert.Throws<NotSupportedException>(() => responseStream.Write(new byte[1], 0, 1));
#if !NETFRAMEWORK
                        Assert.Throws<NotSupportedException>(() => responseStream.Write(new Span<byte>(new byte[1])));
                        await Assert.ThrowsAsync<NotSupportedException>(async () => await responseStream.WriteAsync(new Memory<byte>(new byte[1])));
#endif
                        await Assert.ThrowsAsync<NotSupportedException>(async () => await responseStream.WriteAsync(new byte[1], 0, 1));
                        Assert.Throws<NotSupportedException>(() => responseStream.WriteByte(1));

                        // Invalid arguments
                        var nonWritableStream = new MemoryStream(new byte[1], false);
                        var disposedStream = new MemoryStream();
                        disposedStream.Dispose();
                        Assert.Throws<ArgumentNullException>(() => responseStream.CopyTo(null));
                        Assert.Throws<ArgumentOutOfRangeException>(() => responseStream.CopyTo(Stream.Null, 0));
                        Assert.Throws<ArgumentNullException>(() => { responseStream.CopyToAsync(null, 100, default); });
                        Assert.Throws<ArgumentOutOfRangeException>(() => { responseStream.CopyToAsync(Stream.Null, 0, default); });
                        Assert.Throws<ArgumentOutOfRangeException>(() => { responseStream.CopyToAsync(Stream.Null, -1, default); });
                        Assert.Throws<NotSupportedException>(() => { responseStream.CopyToAsync(nonWritableStream, 100, default); });
                        Assert.Throws<ObjectDisposedException>(() => { responseStream.CopyToAsync(disposedStream, 100, default); });
                        if (PlatformDetection.IsNotBrowser)
                        {
                            Assert.Throws<ArgumentNullException>(() => responseStream.Read(null, 0, 100));
                            Assert.Throws<ArgumentOutOfRangeException>(() => responseStream.Read(new byte[1], -1, 1));
                            Assert.ThrowsAny<ArgumentException>(() => responseStream.Read(new byte[1], 2, 1));
                            Assert.Throws<ArgumentOutOfRangeException>(() => responseStream.Read(new byte[1], 0, -1));
                            Assert.ThrowsAny<ArgumentException>(() => responseStream.Read(new byte[1], 0, 2));
                        }
                        Assert.Throws<ArgumentNullException>(() => responseStream.BeginRead(null, 0, 100, null, null));
                        Assert.Throws<ArgumentOutOfRangeException>(() => responseStream.BeginRead(new byte[1], -1, 1, null, null));
                        Assert.ThrowsAny<ArgumentException>(() => responseStream.BeginRead(new byte[1], 2, 1, null, null));
                        Assert.Throws<ArgumentOutOfRangeException>(() => responseStream.BeginRead(new byte[1], 0, -1, null, null));
                        Assert.ThrowsAny<ArgumentException>(() => responseStream.BeginRead(new byte[1], 0, 2, null, null));
                        Assert.Throws<ArgumentNullException>(() => responseStream.EndRead(null));
                        Assert.Throws<ArgumentNullException>(() => { responseStream.ReadAsync(null, 0, 100, default); });
                        Assert.Throws<ArgumentOutOfRangeException>(() => { responseStream.ReadAsync(new byte[1], -1, 1, default); });
                        Assert.ThrowsAny<ArgumentException>(() => { responseStream.ReadAsync(new byte[1], 2, 1, default); });
                        Assert.Throws<ArgumentOutOfRangeException>(() => { responseStream.ReadAsync(new byte[1], 0, -1, default); });
                        Assert.ThrowsAny<ArgumentException>(() => { responseStream.ReadAsync(new byte[1], 0, 2, default); });

                        // Various forms of reading
                        var buffer = new byte[1];
                        var buffer2 = new byte[2];

                        // The browser and WasiHttpHandler response streams only support asynchronous reads.
                        if (PlatformDetection.IsBrowser || IsWasiHttpHandler)
                        {
#if !NETFRAMEWORK
                            if (slowChunks)
                            {
                                Assert.Equal(1, await responseStream.ReadAsync(new Memory<byte>(buffer2)));
                                Assert.Equal((byte)'h', buffer2[0]);
                                tcs.SetResult(true);
                            }
                            else
                            {
                                Assert.Equal('h', await responseStream.ReadByteAsync());
                            }
                            Assert.Equal('e', await responseStream.ReadByteAsync());
                            Assert.Equal(1, await responseStream.ReadAsync(new Memory<byte>(buffer)));
                            Assert.Equal((byte)'l', buffer[0]);

                            Assert.Equal(1, await responseStream.ReadAsync(buffer, 0, 1));
                            Assert.Equal((byte)'l', buffer[0]);

                            Assert.Equal(1, await responseStream.ReadAsync(buffer));
                            Assert.Equal((byte)'o', buffer[0]);

                            Assert.Equal(1, await responseStream.ReadAsync(buffer, 0, 1));
                            Assert.Equal((byte)' ', buffer[0]);

                            // Doing any of these 0-byte reads causes the connection to fail.
                            Assert.Equal(0, await responseStream.ReadAsync(Memory<byte>.Empty));
                            Assert.Equal(0, await responseStream.ReadAsync(Array.Empty<byte>(), 0, 0));

                            // And copying
                            var ms = new MemoryStream();
                            await responseStream.CopyToAsync(ms);
                            Assert.Equal("world", Encoding.ASCII.GetString(ms.ToArray()));

                            // Read and copy again once we've exhausted all data
                            ms = new MemoryStream();
                            await responseStream.CopyToAsync(ms);
                            Assert.Equal(0, ms.Length);
                            Assert.Equal(0, await responseStream.ReadAsync(buffer, 0, 1));
                            Assert.Equal(0, await responseStream.ReadAsync(new Memory<byte>(buffer)));
#endif
                        }
                        else
                        {
                            Assert.Equal('h', responseStream.ReadByte());
                            Assert.Equal(1, await Task.Factory.FromAsync(responseStream.BeginRead, responseStream.EndRead, buffer, 0, 1, null));
                            Assert.Equal((byte)'e', buffer[0]);


#if !NETFRAMEWORK
                            Assert.Equal(1, await responseStream.ReadAsync(new Memory<byte>(buffer)));
#else
                            Assert.Equal(1, await responseStream.ReadAsync(buffer, 0, 1));
#endif
                            Assert.Equal((byte)'l', buffer[0]);

                            Assert.Equal(1, await responseStream.ReadAsync(buffer, 0, 1));
                            Assert.Equal((byte)'l', buffer[0]);

#if !NETFRAMEWORK
                            Assert.Equal(1, responseStream.Read(new Span<byte>(buffer)));
#else
                            Assert.Equal(1, await responseStream.ReadAsync(buffer, 0, 1));
#endif
                            Assert.Equal((byte)'o', buffer[0]);

                            Assert.Equal(1, responseStream.Read(buffer, 0, 1));
                            Assert.Equal((byte)' ', buffer[0]);

                            // Doing any of these 0-byte reads causes the connection to fail.
                            Assert.Equal(0, await Task.Factory.FromAsync(responseStream.BeginRead, responseStream.EndRead, Array.Empty<byte>(), 0, 0, null));
#if !NETFRAMEWORK
                            Assert.Equal(0, await responseStream.ReadAsync(Memory<byte>.Empty));
#endif
                            Assert.Equal(0, await responseStream.ReadAsync(Array.Empty<byte>(), 0, 0));
#if !NETFRAMEWORK
                            Assert.Equal(0, responseStream.Read(Span<byte>.Empty));
#endif
                            Assert.Equal(0, responseStream.Read(Array.Empty<byte>(), 0, 0));

                            // And copying
                            var ms = new MemoryStream();
                            await responseStream.CopyToAsync(ms);
                            Assert.Equal("world", Encoding.ASCII.GetString(ms.ToArray()));

                            // Read and copy again once we've exhausted all data
                            ms = new MemoryStream();
                            await responseStream.CopyToAsync(ms);
                            responseStream.CopyTo(ms);
                            Assert.Equal(0, ms.Length);
                            Assert.Equal(-1, responseStream.ReadByte());
                            Assert.Equal(0, responseStream.Read(buffer, 0, 1));
#if !NETFRAMEWORK
                            Assert.Equal(0, responseStream.Read(new Span<byte>(buffer)));
#endif
                            Assert.Equal(0, await responseStream.ReadAsync(buffer, 0, 1));
#if !NETFRAMEWORK
                            Assert.Equal(0, await responseStream.ReadAsync(new Memory<byte>(buffer)));
#endif
                            Assert.Equal(0, await Task.Factory.FromAsync(responseStream.BeginRead, responseStream.EndRead, buffer, 0, 1, null));
                        }
                    }
                }
            }, async server =>
            {
                await server.AcceptConnectionAsync(async connection =>
                {
                    await connection.ReadRequestDataAsync();
                    switch (chunked)
                    {
                        case true:
                            await connection.SendResponseAsync(HttpStatusCode.OK, headers: new HttpHeaderData[] { new HttpHeaderData("Transfer-Encoding", "chunked") }, isFinal: false);
                            if (PlatformDetection.IsBrowser && slowChunks)
                            {
                                await connection.SendResponseBodyAsync("1\r\nh\r\n", false);
                                await tcs.Task;
                                await connection.SendResponseBodyAsync("2\r\nel\r\n", false);
                                await connection.SendResponseBodyAsync("8\r\nlo world\r\n", false);
                                await connection.SendResponseBodyAsync("0\r\n\r\n", true);
                            }
                            else
                            {
                                await connection.SendResponseBodyAsync("3\r\nhel\r\n8\r\nlo world\r\n0\r\n\r\n");
                            }
                            break;

                        case false:
                            await connection.SendResponseAsync(HttpStatusCode.OK, headers: new HttpHeaderData[] { new HttpHeaderData("Content-Length", "11") }, content: "hello world");
                            break;

                        case null:
                            // This inject Content-Length header with null value to hint Loopback code to not include one automatically.
                            await connection.SendResponseAsync(HttpStatusCode.OK, headers: new HttpHeaderData[] { new HttpHeaderData("Content-Length", null) }, isFinal: false);
                            await connection.SendResponseBodyAsync("hello world");
                            break;
                    }
                });
            });
        }

        [Fact]
        public async Task ReadAsStreamAsync_EmptyResponseBody_HandlerProducesWellBehavedResponseStream()
        {
            if (IsWinHttpHandler && UseVersion >= HttpVersion20.Value)
            {
                return;
            }

            await LoopbackServerFactory.CreateClientAndServerAsync(async uri =>
            {
                using (var client = new HttpMessageInvoker(CreateHttpClientHandler()))
                {
                    var request = new HttpRequestMessage(HttpMethod.Get, uri) { Version = UseVersion };

                    using (HttpResponseMessage response = await client.SendAsync(TestAsync, request, CancellationToken.None))
                    using (Stream responseStream = await response.Content.ReadAsStreamAsync(TestAsync))
                    {
                        // Boolean properties returning correct values
                        Assert.True(responseStream.CanRead);
                        Assert.False(responseStream.CanWrite);
                        Assert.False(responseStream.CanSeek);

                        // Not supported operations
                        Assert.Throws<NotSupportedException>(() => responseStream.BeginWrite(new byte[1], 0, 1, null, null));
                        if (!responseStream.CanSeek)
                        {
                            Assert.Throws<NotSupportedException>(() => responseStream.Length);
                            Assert.Throws<NotSupportedException>(() => responseStream.Position);
                            Assert.Throws<NotSupportedException>(() => responseStream.Position = 0);
                            Assert.Throws<NotSupportedException>(() => responseStream.Seek(0, SeekOrigin.Begin));
                        }
                        Assert.Throws<NotSupportedException>(() => responseStream.SetLength(0));
                        Assert.Throws<NotSupportedException>(() => responseStream.Write(new byte[1], 0, 1));
#if !NETFRAMEWORK
                        Assert.Throws<NotSupportedException>(() => responseStream.Write(new Span<byte>(new byte[1])));
                        await Assert.ThrowsAsync<NotSupportedException>(async () => await responseStream.WriteAsync(new Memory<byte>(new byte[1])));
#endif
                        await Assert.ThrowsAsync<NotSupportedException>(async () => await responseStream.WriteAsync(new byte[1], 0, 1));
                        Assert.Throws<NotSupportedException>(() => responseStream.WriteByte(1));

                        // Invalid arguments
                        var nonWritableStream = new MemoryStream(new byte[1], false);
                        var disposedStream = new MemoryStream();
                        disposedStream.Dispose();
                        Assert.Throws<ArgumentNullException>(() => responseStream.CopyTo(null));
                        Assert.Throws<ArgumentOutOfRangeException>(() => responseStream.CopyTo(Stream.Null, 0));
                        Assert.Throws<ArgumentNullException>(() => { responseStream.CopyToAsync(null, 100, default); });
                        Assert.Throws<ArgumentOutOfRangeException>(() => { responseStream.CopyToAsync(Stream.Null, 0, default); });
                        Assert.Throws<ArgumentOutOfRangeException>(() => { responseStream.CopyToAsync(Stream.Null, -1, default); });
                        Assert.Throws<NotSupportedException>(() => { responseStream.CopyToAsync(nonWritableStream, 100, default); });
                        Assert.Throws<ObjectDisposedException>(() => { responseStream.CopyToAsync(disposedStream, 100, default); });
                        if (PlatformDetection.IsNotBrowser)
                        {
                            Assert.Throws<ArgumentNullException>(() => responseStream.Read(null, 0, 100));
                            Assert.Throws<ArgumentOutOfRangeException>(() => responseStream.Read(new byte[1], -1, 1));
                            Assert.ThrowsAny<ArgumentException>(() => responseStream.Read(new byte[1], 2, 1));
                            Assert.Throws<ArgumentOutOfRangeException>(() => responseStream.Read(new byte[1], 0, -1));
                            Assert.ThrowsAny<ArgumentException>(() => responseStream.Read(new byte[1], 0, 2));
                        }
                        Assert.Throws<ArgumentNullException>(() => responseStream.BeginRead(null, 0, 100, null, null));
                        Assert.Throws<ArgumentOutOfRangeException>(() => responseStream.BeginRead(new byte[1], -1, 1, null, null));
                        Assert.ThrowsAny<ArgumentException>(() => responseStream.BeginRead(new byte[1], 2, 1, null, null));
                        Assert.Throws<ArgumentOutOfRangeException>(() => responseStream.BeginRead(new byte[1], 0, -1, null, null));
                        Assert.ThrowsAny<ArgumentException>(() => responseStream.BeginRead(new byte[1], 0, 2, null, null));
                        Assert.Throws<ArgumentNullException>(() => responseStream.EndRead(null));
                        Assert.Throws<ArgumentNullException>(() => { responseStream.CopyTo(null); });
                        Assert.Throws<ArgumentNullException>(() => { responseStream.CopyToAsync(null, 100, default); });
                        Assert.Throws<ArgumentNullException>(() => { responseStream.CopyToAsync(null, 100, default); });
                        Assert.Throws<ArgumentNullException>(() => { responseStream.ReadAsync(null, 0, 100, default); });
                        Assert.Throws<ArgumentNullException>(() => { responseStream.BeginRead(null, 0, 100, null, null); });

                        // Empty reads
                        var buffer = new byte[1];
                        if (PlatformDetection.IsNotBrowser)
                        {
                            // WasiHttpHandler's response stream doesn't support synchronous reads.
                            if (!IsWasiHttpHandler)
                            {
                                Assert.Equal(-1, responseStream.ReadByte());
                            }
                            Assert.Equal(0, await Task.Factory.FromAsync(responseStream.BeginRead, responseStream.EndRead, buffer, 0, 1, null));
                        }
#if !NETFRAMEWORK
                        Assert.Equal(0, await responseStream.ReadAsync(new Memory<byte>(buffer)));
#endif
                        Assert.Equal(0, await responseStream.ReadAsync(buffer, 0, 1));
                        if (PlatformDetection.IsNotBrowser && !IsWasiHttpHandler)
                        {
#if !NETFRAMEWORK
                            Assert.Equal(0, responseStream.Read(new Span<byte>(buffer)));
#endif
                            Assert.Equal(0, responseStream.Read(buffer, 0, 1));
                        }

                        // Empty copies
                        var ms = new MemoryStream();
                        await responseStream.CopyToAsync(ms);
                        Assert.Equal(0, ms.Length);
                        if (PlatformDetection.IsNotBrowser && !IsWasiHttpHandler)
                        {
                            responseStream.CopyTo(ms);
                            Assert.Equal(0, ms.Length);
                        }
                    }
                }
            },
            server => server.AcceptConnectionSendResponseAndCloseAsync());
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsChromium))]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/65429", typeof(PlatformDetection), nameof(PlatformDetection.IsNodeJS))]
        public async Task ReadAsStreamAsync_StreamingCancellation()
        {
            var tcs = new TaskCompletionSource<bool>();
            var tcs2 = new TaskCompletionSource<bool>();
            await LoopbackServerFactory.CreateClientAndServerAsync(async uri =>
            {
                var request = new HttpRequestMessage(HttpMethod.Get, uri) { Version = UseVersion };

                var cts = new CancellationTokenSource();
                using (var client = new HttpMessageInvoker(CreateHttpClientHandler()))
                using (HttpResponseMessage response = await client.SendAsync(TestAsync, request, CancellationToken.None))
                {
                    using (Stream responseStream = await response.Content.ReadAsStreamAsync(TestAsync))
                    {
                        var buffer = new byte[1];
#if !NETFRAMEWORK
                        Assert.Equal(1, await responseStream.ReadAsync(new Memory<byte>(buffer)));
                        Assert.Equal((byte)'h', buffer[0]);
                        var sizePromise = responseStream.ReadAsync(new Memory<byte>(buffer), cts.Token);
                        await tcs2.Task; // wait for the request and response header to be sent
                        cts.Cancel();
                        await Assert.ThrowsAsync<TaskCanceledException>(async () => await sizePromise);
                        tcs.SetResult(true);
#endif
                    }
                }
            }, async server =>
            {
                await server.AcceptConnectionAsync(async connection =>
                {
                    await connection.ReadRequestDataAsync();
                    await connection.SendResponseAsync(HttpStatusCode.OK, headers: new HttpHeaderData[] { new HttpHeaderData("Transfer-Encoding", "chunked") }, isFinal: false);
                    await connection.SendResponseBodyAsync("1\r\nh\r\n", false);
                    tcs2.SetResult(true);
                    await tcs.Task;
                });
            });
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsBrowser))]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/86317", typeof(PlatformDetection), nameof(PlatformDetection.IsNodeJS))]
        public async Task ReadAsStreamAsync_Cancellation()
        {
            var tcs = new TaskCompletionSource<bool>();
            var tcs2 = new TaskCompletionSource<bool>();
            await LoopbackServerFactory.CreateClientAndServerAsync(async uri =>
            {
                var request = new HttpRequestMessage(HttpMethod.Get, uri) { Version = UseVersion };
                var cts = new CancellationTokenSource();
                using (var client = new HttpMessageInvoker(CreateHttpClientHandler()))
                {
                    var responsePromise = client.SendAsync(TestAsync, request, cts.Token);
                    await tcs2.Task; // wait for the request to be sent
                    cts.Cancel();
                    await Assert.ThrowsAsync<TaskCanceledException>(async () => await responsePromise);
                    tcs.SetResult(true);
                }
            }, async server =>
            {
                await server.AcceptConnectionAsync(async connection =>
                {
                    await connection.ReadRequestDataAsync();
                    tcs2.SetResult(true);
                    try
                    {
                        await connection.SendResponseAsync(HttpStatusCode.OK, headers: new HttpHeaderData[] { new HttpHeaderData("Transfer-Encoding", "chunked") }, isFinal: false);
                        await connection.SendResponseBodyAsync("1\r\nh\r\n", false);
                    }
#if !NETFRAMEWORK
                    catch (QuicException ex) when (ex.ApplicationErrorCode == 0x10c /*H3_REQUEST_CANCELLED*/)
                    {
                        // The request was cancelled before we sent the body, ignore
                    }
#endif
                    catch (IOException ex)
                    {
                        // when testing in the browser, we are using the WebSocket for the loopback
                        // it could get disconnected after the cancellation above, earlier than the server-side gets chance to write the response
                        if (!(ex.InnerException is InvalidOperationException ivd) || !ivd.Message.Contains("The WebSocket is not connected"))
                        {
                            throw;
                        }
                    }
                    catch (ObjectDisposedException) when (PlatformDetection.IsBrowser)
                    {
                        // With multi-threading, the WebSocket close event can be observed before the write,
                        // in which case the stream reports it is closed rather than failing the send.
                    }
                    await tcs.Task;
                });
            });
        }

        [Fact]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/101115", typeof(PlatformDetection), nameof(PlatformDetection.IsFirefox))]
        public async Task Dispose_DisposingHandlerCancelsActiveOperationsWithoutResponses()
        {
            if (IsWinHttpHandler && UseVersion >= HttpVersion20.Value)
            {
                return;
            }

            if (UseVersion == HttpVersion30)
            {
                // TODO: Active issue
                return;
            }

            // Tasks are stored and awaited outside of the CreateServerAsync callbacks
            // to let server disposal abort any pending operations.
            Task serverTask1 = null;
            Task serverTask2 = null;

            await LoopbackServerFactory.CreateServerAsync(async (server1, url1) =>
            {
                await LoopbackServerFactory.CreateServerAsync(async (server2, url2) =>
                {
                    await LoopbackServerFactory.CreateServerAsync(async (server3, url3) =>
                    {
                        var unblockServers = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

                        // First server connects but doesn't send any response yet
                        serverTask1 = server1.AcceptConnectionAsync(async connection1 =>
                        {
                            await unblockServers.Task;
                        });

                        // Second server connects and sends some but not all headers
                        serverTask2 = server2.AcceptConnectionAsync(async connection2 =>
                        {
                            await connection2.ReadRequestDataAsync();
                            await connection2.SendPartialResponseHeadersAsync(HttpStatusCode.OK);
                            await unblockServers.Task;
                        });

                        // Third server connects and sends all headers and some but not all of the body
                        Task serverTask3 = server3.AcceptConnectionAsync(async connection3 =>
                        {
                            await connection3.ReadRequestDataAsync();
                            await connection3.SendResponseAsync(HttpStatusCode.OK, new HttpHeaderData[] { new HttpHeaderData("Content-Length", "20") }, isFinal: false);
                            await connection3.SendResponseBodyAsync("1234567890", isFinal: false);
                            await unblockServers.Task;
                            await connection3.SendResponseBodyAsync("1234567890", isFinal: true);
                        });

                        // Make three requests
                        Task<HttpResponseMessage> get1, get2;
                        HttpResponseMessage response3;
                        using (HttpClient client = CreateHttpClient())
                        {
                            get1 = client.GetAsync(url1, HttpCompletionOption.ResponseHeadersRead);
                            get2 = client.GetAsync(url2, HttpCompletionOption.ResponseHeadersRead);
                            response3 = await client.GetAsync(url3, HttpCompletionOption.ResponseHeadersRead);
                        } // Dispose the handler while requests are still outstanding

                        // Requests 1 and 2 should be canceled as we haven't finished receiving their headers
                        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => get1);
                        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => get2);

                        // Request 3 should still be active, and we should be able to receive all of the data.
                        unblockServers.SetResult(true);
                        using (response3)
                        {
                            Assert.Equal("12345678901234567890", await response3.Content.ReadAsStringAsync());
                        }

                        await serverTask3;
                    });
                });
            });

            await IgnoreExceptions(serverTask1);
            await IgnoreExceptions(serverTask2);
        }

        [Theory]
        [InlineData(99)]
        [InlineData(1000)]
        [SkipOnPlatform(TestPlatforms.Browser, "Browser is relaxed about validating HTTP headers")]
        public async Task GetAsync_StatusCodeOutOfRange_ExpectedException(int statusCode)
        {
            if (UseVersion == HttpVersion30)
            {
                // TODO: Try to make this test version-agnostic
                return;
            }

            await LoopbackServer.CreateServerAsync(async (server, url) =>
            {
                using (HttpClient client = CreateHttpClient())
                {
                    Task<HttpResponseMessage> getResponseTask = client.GetAsync(url);
                    await server.AcceptConnectionSendCustomResponseAndCloseAsync(
                            $"HTTP/1.1 {statusCode}\r\n" +
                            $"Date: {DateTimeOffset.UtcNow:R}\r\n" +
                            LoopbackServer.CorsHeaders +
                            "Connection: close\r\n" +
                            "\r\n");

                    await Assert.ThrowsAsync<HttpRequestException>(() => getResponseTask);
                }
            });
        }


        #region Post Methods Tests

        [Fact]
        [SkipOnPlatform(TestPlatforms.Browser, "ExpectContinue not supported on Browser")]
        public async Task GetAsync_ExpectContinueTrue_NoContent_StillSendsHeader()
        {
            if (IsWinHttpHandler && UseVersion >= HttpVersion20.Value)
            {
                return;
            }

            if (UseVersion == HttpVersion30)
            {
                // TODO: ActiveIssue
                return;
            }

            const string ExpectedContent = "Hello, expecting and continuing world.";
            var clientCompleted = new TaskCompletionSource<bool>();
            await LoopbackServerFactory.CreateClientAndServerAsync(async uri =>
            {
                using (HttpClient client = CreateHttpClient())
                {
                    client.DefaultRequestHeaders.ExpectContinue = true;
                    Assert.Equal(ExpectedContent, await client.GetStringAsync(uri));
                    clientCompleted.SetResult(true);
                }
            }, async server =>
            {
                await server.AcceptConnectionAsync(async connection =>
                {
                    HttpRequestData requestData = await connection.ReadRequestDataAsync();
                    Assert.Equal("100-continue", requestData.GetSingleHeaderValue("Expect"));

                    await connection.SendResponseAsync(HttpStatusCode.Continue, isFinal: false);
                    await connection.SendResponseAsync(HttpStatusCode.OK, new HttpHeaderData[] { new HttpHeaderData("Content-Length", ExpectedContent.Length.ToString()) }, isFinal: false);
                    await connection.SendResponseBodyAsync(ExpectedContent);
                    await clientCompleted.Task; // make sure server closing the connection isn't what let the client complete
                });
            });
        }

        public static IEnumerable<object[]> Interim1xxStatusCode()
        {
            yield return new object[] { (HttpStatusCode)100 }; // 100 Continue.
            // 101 SwitchingProtocols will be treated as a final status code.
            yield return new object[] { (HttpStatusCode)102 }; // 102 Processing.
            yield return new object[] { (HttpStatusCode)103 }; // 103 EarlyHints.
            yield return new object[] { (HttpStatusCode)150 };
            yield return new object[] { (HttpStatusCode)180 };
            yield return new object[] { (HttpStatusCode)199 };
        }

        [Theory]
        [MemberData(nameof(Interim1xxStatusCode))]
        [SkipOnPlatform(TestPlatforms.Browser, "CookieContainer is not supported on Browser")]
        public async Task SendAsync_1xxResponsesWithHeaders_InterimResponsesHeadersIgnored(HttpStatusCode responseStatusCode)
        {
            if (IsWasiHttpHandler)
            {
                // WasiHttpHandler doesn't support CookieContainer.
                return;
            }

            if (IsWinHttpHandler && UseVersion >= HttpVersion20.Value)
            {
                return;
            }

            if (UseVersion == HttpVersion30)
            {
                // TODO: ActiveIssue
                return;
            }

            var clientFinished = new TaskCompletionSource<bool>();
            const string TestString = "test";
            const string CookieHeaderExpected = "yummy_cookie=choco";
            const string SetCookieExpected = "theme=light";
            const string ContentTypeHeaderExpected = "text/html";

            const string SetCookieIgnored1 = "hello=world";
            const string SetCookieIgnored2 = "net=core";

            await LoopbackServerFactory.CreateClientAndServerAsync(async uri =>
            {
                using (var handler = CreateHttpClientHandler())
                using (HttpClient client = CreateHttpClient(handler))
                {
                    HttpRequestMessage initialMessage = new HttpRequestMessage(HttpMethod.Post, uri) { Version = UseVersion };
                    initialMessage.Content = new StringContent(TestString);
                    initialMessage.Headers.ExpectContinue = true;
                    HttpResponseMessage response = await client.SendAsync(TestAsync, initialMessage);

                    // Verify status code.
                    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                    // Verify Cookie header.
                    Assert.Equal(1, response.Headers.GetValues("Cookie").Count());
                    Assert.Equal(CookieHeaderExpected, response.Headers.GetValues("Cookie").First().ToString());
                    // Verify Set-Cookie header.
                    Assert.Equal(1, handler.CookieContainer.Count);
                    Assert.Equal(SetCookieExpected, handler.CookieContainer.GetCookieHeader(uri));
                    // Verify Content-type header.
                    Assert.Equal(ContentTypeHeaderExpected, response.Content.Headers.ContentType.ToString());
                    clientFinished.SetResult(true);
                }
            }, async server =>
            {
                await server.AcceptConnectionAsync(async connection =>
                {
                    // Send 100-Continue responses with additional headers.
                    HttpRequestData requestData = await connection.ReadRequestDataAsync(readBody: true);
                    await connection.SendResponseAsync(responseStatusCode, headers: new HttpHeaderData[] {
                            new HttpHeaderData("Cookie", "ignore_cookie=choco1"),
                            new HttpHeaderData("Content-type", "text/xml"),
                            new HttpHeaderData("Set-Cookie", SetCookieIgnored1)}, isFinal: false);

                    await connection.SendResponseAsync(responseStatusCode, headers: new HttpHeaderData[] {
                        new HttpHeaderData("Cookie", "ignore_cookie=choco2"),
                        new HttpHeaderData("Content-type", "text/plain"),
                        new HttpHeaderData("Set-Cookie", SetCookieIgnored2)}, isFinal: false);

                    Assert.Equal(TestString, Encoding.ASCII.GetString(requestData.Body));

                    // Send final status code.
                    await connection.SendResponseAsync(HttpStatusCode.OK, headers: new HttpHeaderData[] {
                        new HttpHeaderData("Cookie", CookieHeaderExpected),
                        new HttpHeaderData("Content-type", ContentTypeHeaderExpected),
                        new HttpHeaderData("Set-Cookie", SetCookieExpected)});

                    await clientFinished.Task;
                });
            });
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsNotNodeJS))]
        [MemberData(nameof(Interim1xxStatusCode))]
        public async Task SendAsync_Unexpected1xxResponses_DropAllInterimResponses(HttpStatusCode responseStatusCode)
        {
            if (IsWinHttpHandler && UseVersion >= HttpVersion20.Value)
            {
                return;
            }

            if (UseVersion == HttpVersion30)
            {
                // TODO: ActiveIssue
                return;
            }

            var clientFinished = new TaskCompletionSource<bool>();
            const string TestString = "test";

            await LoopbackServerFactory.CreateClientAndServerAsync(async uri =>
            {
                using (HttpClient client = CreateHttpClient())
                {
                    HttpRequestMessage initialMessage = new HttpRequestMessage(HttpMethod.Post, uri) { Version = UseVersion };
                    initialMessage.Content = new StringContent(TestString);
                    // No ExpectContinue header.
                    initialMessage.Headers.ExpectContinue = false;
                    HttpResponseMessage response = await client.SendAsync(TestAsync, initialMessage);

                    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                    clientFinished.SetResult(true);
                }
            }, async server =>
            {
                await server.AcceptConnectionAsync(async connection =>
                {
                    // Send unexpected 1xx responses.
                    HttpRequestData requestData = await connection.ReadRequestDataAsync(readBody: false);
                    await connection.SendResponseAsync(responseStatusCode, isFinal: false);
                    await connection.SendResponseAsync(responseStatusCode, isFinal: false);
                    await connection.SendResponseAsync(responseStatusCode, isFinal: false);

                    byte[] body = await connection.ReadRequestBodyAsync();
                    Assert.Equal(TestString, Encoding.ASCII.GetString(body));

                    // Send final status code.
                    await connection.SendResponseAsync(HttpStatusCode.OK);
                    await clientFinished.Task;
                });
            });
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.Browser, "ExpectContinue not supported on Browser")]
        public async Task SendAsync_MultipleExpected100Responses_ReceivesCorrectResponse()
        {
            if (IsWinHttpHandler && UseVersion >= HttpVersion20.Value)
            {
                return;
            }

            if (UseVersion == HttpVersion30)
            {
                return;
            }

            var clientFinished = new TaskCompletionSource<bool>();
            const string TestString = "test";

            await LoopbackServerFactory.CreateClientAndServerAsync(async uri =>
            {
                using (HttpClient client = CreateHttpClient())
                {
                    HttpRequestMessage initialMessage = new HttpRequestMessage(HttpMethod.Post, uri) { Version = UseVersion };
                    initialMessage.Content = new StringContent(TestString);
                    initialMessage.Headers.ExpectContinue = true;
                    HttpResponseMessage response = await client.SendAsync(TestAsync, initialMessage);

                    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                    clientFinished.SetResult(true);
                }
            }, async server =>
            {
                await server.AcceptConnectionAsync(async connection =>
                {
                    await connection.ReadRequestDataAsync(readBody: false);
                    // Send multiple 100-Continue responses.
                    for (int count = 0; count < 4; count++)
                    {
                        await connection.SendResponseAsync(HttpStatusCode.Continue, isFinal: false);
                    }

                    byte[] body = await connection.ReadRequestBodyAsync();
                    Assert.Equal(TestString, Encoding.ASCII.GetString(body));

                    // Send final status code.
                    await connection.SendResponseAsync(HttpStatusCode.OK);
                    await clientFinished.Task;
                });
            });
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.Browser, "ExpectContinue not supported on Browser")]
        public async Task SendAsync_Expect100Continue_RequestBodyFails_ThrowsContentException()
        {
            if (IsWinHttpHandler)
            {
                return;
            }
            if (!TestAsync && UseVersion >= HttpVersion20.Value)
            {
                return;
            }

            if (UseVersion == HttpVersion30)
            {
                // TODO: ActiveIssue
                return;
            }

            var clientFinished = new TaskCompletionSource<bool>();

            await LoopbackServerFactory.CreateClientAndServerAsync(async uri =>
            {
                using (HttpClient client = CreateHttpClient())
                {
                    HttpRequestMessage initialMessage = new HttpRequestMessage(HttpMethod.Post, uri) { Version = UseVersion };
                    initialMessage.Content = new ThrowingContent(() => new ThrowingContentException());
                    initialMessage.Headers.ExpectContinue = true;
                    await Assert.ThrowsAsync<ThrowingContentException>(() => client.SendAsync(TestAsync, initialMessage));

                    clientFinished.SetResult(true);
                }
            }, async server =>
            {
                Task serverTask = server.AcceptConnectionAsync(async connection =>
                {
                    await IgnoreExceptions(connection.ReadRequestDataAsync(readBody: true));
                });

                if (IsWasiHttpHandler)
                {
                    // The wasi:http host may abandon the request before it connects to the server.
                    await Task.WhenAny(serverTask, clientFinished.Task);
                }
                else
                {
                    await serverTask;
                }
            });
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.Browser, "ExpectContinue not supported on Browser")]
        public async Task SendAsync_No100ContinueReceived_RequestBodySentEventually()
        {
            if (IsWinHttpHandler && UseVersion >= HttpVersion20.Value)
            {
                return;
            }

            if (UseVersion == HttpVersion30)
            {
                // TODO: ActiveIssue
                return;
            }

            var clientFinished = new TaskCompletionSource<bool>();
            const string RequestString = "request";
            const string ResponseString = "response";

            await LoopbackServerFactory.CreateClientAndServerAsync(async uri =>
            {
                using (HttpClient client = CreateHttpClient())
                {
                    HttpRequestMessage initialMessage = new HttpRequestMessage(HttpMethod.Post, uri) { Version = UseVersion };
                    initialMessage.Content = new StringContent(RequestString);
                    initialMessage.Headers.ExpectContinue = true;
                    using (HttpResponseMessage response = await client.SendAsync(TestAsync, initialMessage))
                    {
                        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                        Assert.Equal(ResponseString, await response.Content.ReadAsStringAsync());
                    }

                    clientFinished.SetResult(true);
                }
            }, async server =>
            {
                await server.AcceptConnectionAsync(async connection =>
                {
                    await connection.ReadRequestDataAsync(readBody: false);

                    await connection.SendResponseAsync(HttpStatusCode.OK, headers: new HttpHeaderData[] { new HttpHeaderData("Content-Length", $"{ResponseString.Length}") }, isFinal: false);

                    byte[] body = await connection.ReadRequestBodyAsync();
                    Assert.Equal(RequestString, Encoding.ASCII.GetString(body));

                    await connection.SendResponseBodyAsync(ResponseString);

                    await clientFinished.Task;
                });
            });
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.Browser, "Switching protocol is not supported on Browser")]
        public async Task SendAsync_101SwitchingProtocolsResponse_Success()
        {
            // WinHttpHandler and CurlHandler will hang, waiting for additional response.
            // Other handlers will accept 101 as a final response.
            if (IsWinHttpHandler)
            {
                return;
            }

            if (LoopbackServerFactory.Version >= HttpVersion20.Value)
            {
                // Upgrade is not supported on HTTP/2 and later
                return;
            }

            var clientFinished = new TaskCompletionSource<bool>();

            await LoopbackServer.CreateClientAndServerAsync(async uri =>
            {
                using (HttpClient client = CreateHttpClient())
                {
                    HttpResponseMessage response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead);
                    Assert.Equal(HttpStatusCode.SwitchingProtocols, response.StatusCode);
                    clientFinished.SetResult(true);
                }
            }, async server =>
            {
                await server.AcceptConnectionAsync(async connection =>
                {
                    // Send a valid 101 Switching Protocols response.
                    await connection.ReadRequestHeaderAndSendCustomResponseAsync(
                        "HTTP/1.1 101 Switching Protocols\r\n" + "Upgrade: websocket\r\n" + "Connection: Upgrade\r\n\r\n");
                    await clientFinished.Task;
                });
            });
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsNotNodeJS))]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task PostAsync_ThrowFromContentCopy_RequestFails(bool syncFailure, bool enableWasmStreaming)
        {
            if (UseVersion == HttpVersion30)
            {
                // TODO: Make this version-indepdendent
                return;
            }

            if (enableWasmStreaming && !PlatformDetection.IsBrowser)
            {
                // enableWasmStreaming makes only sense on Browser platform
                return;
            }

            if (enableWasmStreaming && PlatformDetection.IsBrowser && UseVersion < HttpVersion20.Value)
            {
                // Browser request streaming is only supported on HTTP/2 or higher
                return;
            }

            await LoopbackServer.CreateServerAsync(async (server, uri) =>
            {
                Task responseTask = server.AcceptConnectionAsync(async connection =>
                {
                    var buffer = new byte[1000];
                    while (await connection.ReadAsync(new Memory<byte>(buffer), 0, buffer.Length) != 0) ;
                });

                using (HttpClient client = CreateHttpClient())
                {
                    Exception error = new FormatException();
                    var content = new StreamContent(new DelegateStream(
                        canSeekFunc: () => true,
                        lengthFunc: () => 12345678,
                        positionGetFunc: () => 0,
                        canReadFunc: () => true,
                        readFunc: (buffer, offset, count) => throw error,
                        readAsyncFunc: (buffer, offset, count, cancellationToken) => syncFailure ? throw error : Task.Delay(1).ContinueWith<int>(_ => throw error)));
                    var request = new HttpRequestMessage(HttpMethod.Post, uri);
                    request.Content = content;

                    if (PlatformDetection.IsBrowser)
                    {
                        if (enableWasmStreaming)
                        {
#if !NETFRAMEWORK
                            request.Options.Set(new HttpRequestOptionsKey<bool>("WebAssemblyEnableStreamingRequest"), true);
#endif
                        }
                    }

                    Assert.Same(error, await Assert.ThrowsAsync<FormatException>(() => client.SendAsync(request)));
                }
            });
        }

        [Theory]
        [InlineData(HttpStatusCode.MethodNotAllowed, "Custom description")]
        [InlineData(HttpStatusCode.MethodNotAllowed, "")]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/54163", TestPlatforms.Browser)]
        public async Task GetAsync_CallMethod_ExpectedStatusLine(HttpStatusCode statusCode, string reasonPhrase)
        {
            if (IsWasiHttpHandler)
            {
                // wasi:http doesn't expose the reason phrase.
                return;
            }

            if (LoopbackServerFactory.Version >= HttpVersion20.Value)
            {
                // Custom messages are not supported on HTTP2 and later.
                return;
            }

            await LoopbackServer.CreateClientAndServerAsync(async uri =>
            {
                using (HttpClient client = CreateHttpClient())
                using (HttpResponseMessage response = await client.GetAsync(uri))
                {
                    Assert.Equal(statusCode, response.StatusCode);
                    Assert.Equal(reasonPhrase, response.ReasonPhrase);
                }
            }, server => server.AcceptConnectionSendCustomResponseAndCloseAsync(
                $"HTTP/1.1 {(int)statusCode} {reasonPhrase}\r\n{LoopbackServer.CorsHeaders}Content-Length: 0\r\n\r\n"));
        }

        #endregion

        #region Version tests

        [SkipOnPlatform(TestPlatforms.Browser, "Version is not supported on Browser")]
        [Fact]
        public async Task SendAsync_RequestVersion10_ServerReceivesVersion10Request()
        {
            if (IsWasiHttpHandler)
            {
                // wasi:http doesn't let the client choose the HTTP version.
                return;
            }

            // Test is not supported for WinHttpHandler and HTTP/2
            if (IsWinHttpHandler && UseVersion >= HttpVersion20.Value)
            {
                return;
            }

            Version receivedRequestVersion = await SendRequestAndGetRequestVersionAsync(new Version(1, 0));
            Assert.Equal(new Version(1, 0), receivedRequestVersion);
        }

        [SkipOnPlatform(TestPlatforms.Browser, "Version is not supported on Browser")]
        [Fact]
        public async Task SendAsync_RequestVersion11_ServerReceivesVersion11Request()
        {
            Version receivedRequestVersion = await SendRequestAndGetRequestVersionAsync(new Version(1, 1));
            Assert.Equal(new Version(1, 1), receivedRequestVersion);
        }

        private async Task<Version> SendRequestAndGetRequestVersionAsync(Version requestVersion)
        {
            Version receivedRequestVersion = null;

            await LoopbackServer.CreateServerAsync(async (server, url) =>
            {
                var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Version = requestVersion;

                using (HttpClient client = CreateHttpClient())
                {
                    Task<HttpResponseMessage> getResponse = client.SendAsync(TestAsync, request);
                    Task<List<string>> serverTask = server.AcceptConnectionSendResponseAndCloseAsync();
                    await TestHelper.WhenAllCompletedOrAnyFailed(getResponse, serverTask);

                    List<string> receivedRequest = await serverTask;
                    using (HttpResponseMessage response = await getResponse)
                    {
                        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                    }

                    string statusLine = receivedRequest[0];
                    if (statusLine.Contains("/1.0"))
                    {
                        receivedRequestVersion = new Version(1, 0);
                    }
                    else if (statusLine.Contains("/1.1"))
                    {
                        receivedRequestVersion = new Version(1, 1);
                    }
                    else
                    {
                        Assert.Fail("Invalid HTTP request version");
                    }
                }
            });

            return receivedRequestVersion;
        }

        [Fact]
        public async Task SendAsync_RequestVersion20_HttpNotHttps_NoUpgradeRequest()
        {
            if (IsWinHttpHandler && UseVersion >= HttpVersion20.Value)
            {
                return;
            }

            // Sync API supported only up to HTTP/1.1
            if (!TestAsync)
            {
                return;
            }

            if (UseVersion == HttpVersion30)
            {
                return;
            }

            await LoopbackServerFactory.CreateClientAndServerAsync(async uri =>
            {
                using (HttpClient client = CreateHttpClient())
                {
                    (await client.SendAsync(TestAsync, new HttpRequestMessage(HttpMethod.Get, uri) { Version = new Version(2, 0) })).Dispose();
                }
            }, async server =>
            {
                HttpRequestData requestData = await server.AcceptConnectionSendResponseAndCloseAsync();
                Assert.Equal(0, requestData.GetHeaderValues("Upgrade").Length);
            });
        }

        #endregion

        #region Uri wire transmission encoding tests
        [Fact]
        public async Task SendRequest_UriPathHasReservedChars_ServerReceivedExpectedPath()
        {
            if (IsWinHttpHandler && UseVersion >= HttpVersion20.Value)
            {
                return;
            }

            await LoopbackServerFactory.CreateServerAsync(async (server, rootUrl) =>
            {
                var uri = new Uri($"{rootUrl.Scheme}://{rootUrl.Host}:{rootUrl.Port}/test[]");
                _output.WriteLine(uri.AbsoluteUri.ToString());

                using (HttpClient client = CreateHttpClient())
                {
                    Task<HttpResponseMessage> getResponseTask = client.GetAsync(uri);
                    Task<HttpRequestData> serverTask = server.AcceptConnectionSendResponseAndCloseAsync();

                    await TestHelper.WhenAllCompletedOrAnyFailed(getResponseTask, serverTask);
                    HttpRequestData receivedRequest = await serverTask;
                    using (HttpResponseMessage response = await getResponseTask)
                    {
                        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                        Assert.Equal(uri.PathAndQuery, receivedRequest.Path);
                    }
                }
            });
        }
        #endregion

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsNotBrowserDomSupported))]
        public async Task GetAsync_InvalidUrl_ExpectedExceptionThrown()
        {
            string invalidUri = $"http://nosuchhost.invalid";
            _output.WriteLine($"{DateTime.Now} connecting to {invalidUri}");
            using (HttpClient client = CreateHttpClient())
            {
                await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(invalidUri));
                await Assert.ThrowsAsync<HttpRequestException>(() => client.GetStringAsync(invalidUri));
            }
        }

        // HttpRequestMessage ctor guards against such Uris before .NET 6. We allow passing relative/unknown Uris to BrowserHttpHandler.
        public static bool InvalidRequestUriTest_IsSupported => PlatformDetection.IsNotNetFramework && PlatformDetection.IsNotBrowser;

        [ConditionalFact(typeof(HttpClientHandlerTest), nameof(InvalidRequestUriTest_IsSupported))]
        public async Task SendAsync_InvalidRequestUri_Throws()
        {
            using var invoker = new HttpMessageInvoker(CreateHttpClientHandler());

            var request = new HttpRequestMessage(HttpMethod.Get, (Uri)null);
            await Assert.ThrowsAsync<InvalidOperationException>(() => invoker.SendAsync(request, CancellationToken.None));

            request = new HttpRequestMessage(HttpMethod.Get, new Uri("/relative", UriKind.Relative));
            await Assert.ThrowsAsync<InvalidOperationException>(() => invoker.SendAsync(request, CancellationToken.None));

            request = new HttpRequestMessage(HttpMethod.Get, new Uri("foo://foo.bar"));
            await Assert.ThrowsAsync<NotSupportedException>(() => invoker.SendAsync(request, CancellationToken.None));
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsNotBrowser))]
        [InlineData('\r', HeaderType.Request)]
        [InlineData('\n', HeaderType.Request)]
        [InlineData('\0', HeaderType.Request)]
        [InlineData('\u0100', HeaderType.Request)]
        [InlineData('\u0080', HeaderType.Request)]
        [InlineData('\u009F', HeaderType.Request)]
        [InlineData('\r', HeaderType.Content)]
        [InlineData('\n', HeaderType.Content)]
        [InlineData('\0', HeaderType.Content)]
        [InlineData('\u0100', HeaderType.Content)]
        [InlineData('\u0080', HeaderType.Content)]
        [InlineData('\u009F', HeaderType.Content)]
        [InlineData('\r', HeaderType.Cookie)]
        [InlineData('\n', HeaderType.Cookie)]
        [InlineData('\0', HeaderType.Cookie)]
        [InlineData('\u0100', HeaderType.Cookie)]
        [InlineData('\u0080', HeaderType.Cookie)]
        [InlineData('\u009F', HeaderType.Cookie)]
        public async Task SendAsync_RequestWithDangerousControlHeaderValue_ThrowsHttpRequestException(char dangerousChar, HeaderType headerType)
        {
            if (IsWasiHttpHandler && headerType == HeaderType.Cookie)
            {
                // WasiHttpHandler doesn't support CookieContainer.
                return;
            }

            TaskCompletionSource<bool> acceptConnection = new TaskCompletionSource<bool>();
            SemaphoreSlim clientFinished = new SemaphoreSlim(0);

            await LoopbackServerFactory.CreateClientAndServerAsync(async uri =>
            {
                var handler = CreateHttpClientHandler();

                var request = new HttpRequestMessage(HttpMethod.Get, uri);
                request.Version = UseVersion;
                try
                {
                    switch (headerType)
                    {
                        case HeaderType.Request:
                            request.Headers.Add("Custom-Header", $"HeaderValue{dangerousChar}WithControlChar");
                            break;
                        case HeaderType.Content:
                            request.Content = new StringContent("test content");
                            request.Content.Headers.Add("Custom-Content-Header", $"ContentValue{dangerousChar}WithControlChar");
                            break;
                        case HeaderType.Cookie:
#if WINHTTPHANDLER_TEST
                    handler.CookieUsePolicy = CookieUsePolicy.UseSpecifiedCookieContainer;
#endif
                            handler.CookieContainer = new CookieContainer();
                            handler.CookieContainer.Add(uri, new Cookie("CustomCookie", $"Value{dangerousChar}WithControlChar"));
                            break;
                    }
                }
                catch (FormatException fex) when (fex.Message.Contains("New-line or NUL") && dangerousChar != '\u0100')
                {
                    acceptConnection.SetResult(false);
                    return;
                }
                catch (CookieException) when (dangerousChar != '\u0100')
                {
                    acceptConnection.SetResult(false);
                    return;
                }

                using (var client = new HttpClient(handler))
                {
                    // WinHTTP validates the input before opening connection whereas SocketsHttpHandler opens connection first and validates only when writing to the wire.
                    acceptConnection.SetResult(!IsWinHttpHandler);
                    var ex = await Assert.ThrowsAnyAsync<Exception>(() => client.SendAsync(request));
                    clientFinished.Release();
                    var hrex = Assert.IsType<HttpRequestException>(ex);
                    if (IsWinHttpHandler)
                    {
                        Assert.Contains("Error 87", hrex.InnerException.Message);
                    }
                    else if (!IsWasiHttpHandler) // The wasi:http host validates headers and reports its own error.
                    {
                        var message = UseVersion == HttpVersion30 ? hrex.InnerException.Message : hrex.Message;
                        Assert.Contains("ASCII", message);
                    }
                }
            }, async server =>
            {
                if (await acceptConnection.Task)
                {
                    await IgnoreExceptions(() => server.AcceptConnectionAsync(_ => clientFinished.WaitAsync(TestHelper.PassingTestTimeout)));
                }
            });
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsNotBrowser))]
        [InlineData('\u0001', HeaderType.Request)]
        [InlineData('\u0007', HeaderType.Request)]
        [InlineData('\u007F', HeaderType.Request)]
        [InlineData('\u00A0', HeaderType.Request)]
        [InlineData('\u00A9', HeaderType.Request)]
        [InlineData('\u00FF', HeaderType.Request)]
        [InlineData('\u0001', HeaderType.Content)]
        [InlineData('\u0007', HeaderType.Content)]
        [InlineData('\u007F', HeaderType.Content)]
        [InlineData('\u00A0', HeaderType.Content)]
        [InlineData('\u00A9', HeaderType.Content)]
        [InlineData('\u00FF', HeaderType.Content)]
        [InlineData('\u0001', HeaderType.Cookie)]
        [InlineData('\u0007', HeaderType.Cookie)]
        [InlineData('\u007F', HeaderType.Cookie)]
        [InlineData('\u00A0', HeaderType.Cookie)]
        [InlineData('\u00A9', HeaderType.Cookie)]
        [InlineData('\u00FF', HeaderType.Cookie)]
        public async Task SendAsync_RequestWithLatin1HeaderValue_Succeeds(char safeChar, HeaderType headerType)
        {
            if (!IsWinHttpHandler && safeChar > 0x7F)
            {
                return; // SocketsHttpHandler doesn't support Latin-1 characters in headers without setting header encoding.
            }
            if (IsWasiHttpHandler && (headerType == HeaderType.Cookie || char.IsControl(safeChar)))
            {
                return; // WasiHttpHandler doesn't support CookieContainer, and wasi:http rejects control characters in headers.
            }
            var headerValue = $"HeaderValue{safeChar}WithSafeChar";
            var clientFinished = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var cancellation = new CancellationTokenSource();
            await LoopbackServerFactory.CreateClientAndServerAsync(async uri =>
                {
                    try
                    {
                        var handler = CreateHttpClientHandler();
                        using (var client = new HttpClient(handler))
                        {
                            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                            request.Version = UseVersion;
                            switch (headerType)
                            {
                                case HeaderType.Request:
                                    request.Headers.Add("Custom-Header", headerValue);
                                    break;
                                case HeaderType.Content:
                                    request.Content = new StringContent("test content");
                                    request.Content.Headers.Add("Custom-Content-Header", headerValue);
                                    break;
                                case HeaderType.Cookie:
#if WINHTTPHANDLER_TEST
                                    handler.CookieUsePolicy = CookieUsePolicy.UseSpecifiedCookieContainer;
#endif
                                    handler.CookieContainer = new CookieContainer();
                                    handler.CookieContainer.Add(uri, new Cookie("CustomCookie", headerValue));
                                    break;
                            }

                            using (HttpResponseMessage response = await client.SendAsync(request, cancellation.Token))
                            {
                                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                            }
                        }
                    }
                    finally
                    {
                        clientFinished.SetResult(true);
                    }
                }, async server =>
                {
                    HttpRequestData data;
                    if (IsWinHttpHandler && UseVersion.Major == 2)
                    {
                        GenericLoopbackConnection genericConnection = null;
                        try
                        {
                            genericConnection = await server.EstablishGenericConnectionAsync();
                            var connection = (Http2LoopbackConnection)genericConnection;
                            (int streamId, data) = await connection.ReadAndParseRequestHeaderAsync();
                            await connection.SendGoAway(streamId);
                            await connection.SendResponseHeadersAsync(streamId, endStream: true);

                            // WinHTTP can fail pending native I/O if the server closes before the buffered send completes.
                            await clientFinished.Task.WaitAsync(TestHelper.PassingTestTimeout);
                            await connection.WaitForConnectionShutdownAsync();
                        }
                        catch
                        {
                            cancellation.Cancel();
                            throw;
                        }
                        finally
                        {
                            if (genericConnection is not null)
                            {
                                await genericConnection.DisposeAsync();
                            }
                        }
                    }
                    else
                    {
                        data = await server.AcceptConnectionSendResponseAndCloseAsync();
                    }
                    switch (headerType)
                    {
                        case HeaderType.Request:
                        {
                            var headerLine = DecodeHeaderValue("Custom-Header");
                            var receivedHeaderValue = headerLine.Substring(headerLine.IndexOf("HeaderValue"));
                            Assert.Equal(headerValue, receivedHeaderValue);
                            break;
                        }
                        case HeaderType.Content:
                        {
                            var headerLine = DecodeHeaderValue("Custom-Content-Header");
                            var receivedHeaderValue = headerLine.Substring(headerLine.IndexOf("HeaderValue"));
                            Assert.Equal(headerValue, receivedHeaderValue);
                            break;
                        }
                        case HeaderType.Cookie:
                        {
                            var headerLine = DecodeHeaderValue("cookie");
                            var receivedHeaderValue = headerLine.Substring(headerLine.IndexOf("HeaderValue"));
                            Assert.Equal(headerValue, receivedHeaderValue);
                            break;
                        }
                    }

                    string DecodeHeaderValue(string headerName)
                    {
                        var encoding = Encoding.GetEncoding("ISO-8859-1");
                        HttpHeaderData headerData = data.GetSingleHeaderData(headerName);
                        ReadOnlySpan<byte> raw = headerData.Raw.AsSpan().Slice(headerData.RawValueStart);
                        if (headerData.HuffmanEncoded)
                        {
                            byte[] buffer = new byte[raw.Length * 2];
                            int length = HuffmanDecoder.Decode(raw, buffer);
                            raw = buffer.AsSpan().Slice(0, length);
                        }
                        return encoding.GetString(raw.ToArray());
                    }
                });
        }

        public enum HeaderType
        {
            Request,
            Content,
            Cookie
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsNotBrowser))]
        public async Task LargeUriAndHeaders_Works()
        {
            if (IsWasiHttpHandler)
            {
                // wasi:http rejects the oversized header name.
                return;
            }

            int length = IsWinHttpHandler ? 65_000
                : PlatformDetection.IsAndroid ? 100_000
                : PlatformDetection.Is32BitProcess ? 100_000
                : 10_000_000;

            string longPath = "/" + new string('X', length);
            string longHeaderName = new string('Y', length);
            string longHeaderValue = new string('Z', length);

            await LoopbackServerFactory.CreateClientAndServerAsync(
                async uri =>
                {
                    using HttpClient client = CreateHttpClient();

                    HttpRequestMessage request = CreateRequest(HttpMethod.Get, new UriBuilder(uri) { Path = longPath }.Uri, UseVersion);
                    request.Headers.Add(longHeaderName, longHeaderValue);

                    await client.SendAsync(request);
                },
                async server =>
                {
                    HttpRequestData requestData = await server.HandleRequestAsync();

                    Assert.Equal(longPath, requestData.Path);
                    Assert.Equal(longHeaderValue, requestData.GetSingleHeaderValue(longHeaderName));
                });
        }
    }
}
