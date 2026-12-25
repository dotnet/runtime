// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Test.Common;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.DotNet.XUnitExtensions;
using Xunit;
using Xunit.Abstractions;

namespace System.Net.Http.Functional.Tests
{
    public abstract class SocksProxyTest : HttpClientHandlerTestBase
    {
        public SocksProxyTest(ITestOutputHelper helper) : base(helper) { }

        private static string[] Hosts(string socksScheme) => socksScheme == "socks5" || socksScheme == "socks5h"
            ? new[] { "localhost", "127.0.0.1", "::1" }
            : new[] { "localhost", "127.0.0.1" };

        public static IEnumerable<object[]> TestLoopbackAsync_MemberData() =>
            from scheme in new[] { "socks4", "socks4a", "socks5", "socks5h" }
            from useSsl in BoolValues
            from useAuth in BoolValues
            from host in Hosts(scheme)
            select new object[] { scheme, useSsl, useAuth, host };

        [ConditionalTheory]
        [MemberData(nameof(TestLoopbackAsync_MemberData))]
        public async Task TestLoopbackAsync(string scheme, bool useSsl, bool useAuth, string host)
        {
            if (useSsl && UseVersion == HttpVersion.Version20 && !PlatformDetection.SupportsAlpn)
            {
                return;
            }

            await LoopbackServerFactory.CreateClientAndServerAsync(
                async uri =>
                {
                    await using var proxy = useAuth ? new LoopbackSocksServer("DOTNET", "424242") : new LoopbackSocksServer();
                    using HttpClientHandler handler = CreateHttpClientHandler(allowAllCertificates: true);
                    using HttpClient client = CreateHttpClient(handler);

                    handler.Proxy = new WebProxy($"{scheme}://127.0.0.1:{proxy.Port}");

                    if (useAuth)
                    {
                        handler.Proxy.Credentials = new NetworkCredential("DOTNET", "424242");
                    }

                    uri = new UriBuilder(uri) { Host = host }.Uri;

                    HttpRequestMessage request = CreateRequest(HttpMethod.Get, uri, UseVersion, exactVersion: true);

                    using HttpResponseMessage response = await client.SendAsync(TestAsync, request);
                    string responseString = await response.Content.ReadAsStringAsync();
                    Assert.Equal("Echo", responseString);
                },
                async server => await server.HandleRequestAsync(content: "Echo"),
                options: new GenericLoopbackOptions
                {
                    UseSsl = useSsl,
                    Address = host == "::1" ? IPAddress.IPv6Loopback : IPAddress.Loopback
                });
        }

        public static IEnumerable<object[]> TestExceptionalAsync_MemberData()
        {
            foreach (string scheme in new[] { "socks4", "socks4a" })
            {
                yield return new object[] { scheme, "[::1]", false, null, "SOCKS4 does not support IPv6 addresses." };
                yield return new object[] { scheme, "localhost", true, null, "Failed to authenticate with the SOCKS server." };
                yield return new object[] { scheme, "localhost", true, new NetworkCredential("bad_username", "bad_password"), "Failed to authenticate with the SOCKS server." };
                yield return new object[] { scheme, "localhost", true, new NetworkCredential(new string('a', 256), "foo"), "Encoding the UserName took more than the maximum of 255 bytes." };
            }

            yield return new object[] { "socks4", new string('a', 256), false, null, "Failed to resolve the destination host to an IPv4 address." };

            foreach (string scheme in new[] { "socks4a", "socks5", "socks5h" })
            {
                yield return new object[] { scheme, new string('a', 256), false, null, "Encoding the host took more than the maximum of 255 bytes." };
            }

            yield return new object[] { "socks5", "localhost", true, null, "SOCKS server did not return a suitable authentication method." };
            yield return new object[] { "socks5", "localhost", true, new NetworkCredential("bad_username", "bad_password"), "Failed to authenticate with the SOCKS server." };
            yield return new object[] { "socks5", "localhost", true, new NetworkCredential(new string('a', 256), "foo"), "Encoding the UserName took more than the maximum of 255 bytes." };
            yield return new object[] { "socks5", "localhost", true, new NetworkCredential("foo", new string('a', 256)), "Encoding the Password took more than the maximum of 255 bytes." };
            yield return new object[] { "socks5h", "localhost", true, null, "SOCKS server did not return a suitable authentication method." };
            yield return new object[] { "socks5h", "localhost", true, new NetworkCredential("bad_username", "bad_password"), "Failed to authenticate with the SOCKS server." };
            yield return new object[] { "socks5h", "localhost", true, new NetworkCredential(new string('a', 256), "foo"), "Encoding the UserName took more than the maximum of 255 bytes." };
            yield return new object[] { "socks5h", "localhost", true, new NetworkCredential("foo", new string('a', 256)), "Encoding the Password took more than the maximum of 255 bytes." };
        }

        [Theory]
        [MemberData(nameof(TestExceptionalAsync_MemberData))]
        public async Task TestExceptionalAsync(string scheme, string host, bool useAuth, ICredentials? credentials, string exceptionMessage)
        {
            var proxy = useAuth ? new LoopbackSocksServer("DOTNET", "424242") : new LoopbackSocksServer();
            using HttpClientHandler handler = CreateHttpClientHandler();
            using HttpClient client = CreateHttpClient(handler);

            handler.Proxy = new WebProxy($"{scheme}://127.0.0.1:{proxy.Port}")
            {
                Credentials = credentials
            };

            HttpRequestMessage request = CreateRequest(HttpMethod.Get, new Uri($"http://{host}/"), UseVersion, exactVersion: true);

            // SocksException is not public
            var exception = await Assert.ThrowsAnyAsync<HttpRequestException>(() => client.SendAsync(TestAsync, request));
            var innerException = exception.InnerException;
            Assert.Equal(exceptionMessage, innerException.Message);
            Assert.Equal("SocksException", innerException.GetType().Name);

            await IgnoreExceptions(proxy.DisposeAsync().AsTask());
        }
    }


    [SkipOnPlatform(TestPlatforms.Browser, "UseProxy not supported on Browser")]
    [SkipOnPlatform(TestPlatforms.Wasi, "UseProxy not supported on Wasi")]
    public sealed class SocksProxyTest_Http1_Async : SocksProxyTest
    {
        public SocksProxyTest_Http1_Async(ITestOutputHelper helper) : base(helper) { }
        protected override Version UseVersion => HttpVersion.Version11;

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsReflectionEmitSupported))]
        public async Task SocksNegotiationDisconnect_TriesNextProxy()
        {
            await LoopbackServer.CreateClientAndServerAsync(
                async httpProxyUri =>
                {
                    var socksProxyUri = new Uri("socks5://socks.example.invalid:1080");
                    var socksTransport = new MemoryStream();
                    using var handler = new SocketsHttpHandler
                    {
                        Proxy = OrderedProxy.Create(socksProxyUri, httpProxyUri),
                        ConnectCallback = (context, cancellationToken) =>
                            context.DnsEndPoint.Port == socksProxyUri.Port && context.DnsEndPoint.Host == socksProxyUri.Host
                                ? ValueTask.FromResult<Stream>(socksTransport)
                                : new ValueTask<Stream>(DefaultConnectCallback(context.DnsEndPoint, cancellationToken))
                    };
                    using var client = new HttpClient(handler);

                    Assert.Equal("Fallback", await client.GetStringAsync("http://example.invalid/"));
                    Assert.Equal(new byte[] { 5, 1, 0 }, socksTransport.ToArray());
                },
                server => server.HandleRequestAsync(content: "Fallback"));
        }

        public class OrderedProxy : DispatchProxy
        {
            private object _multiProxy;

            public static IWebProxy Create(Uri first, Uri second)
            {
                // Implement the handler's internal interface without exposing it to the test assembly.
                Assembly assembly = typeof(SocketsHttpHandler).Assembly;
                Type interfaceType = assembly.GetType("System.Net.Http.IMultiWebProxy", throwOnError: true);
                var proxy = (OrderedProxy)DispatchProxy.Create(interfaceType, typeof(OrderedProxy));
                object failedProxyCache = Activator.CreateInstance(assembly.GetType("System.Net.Http.FailedProxyCache", throwOnError: true));
                proxy._multiProxy = interfaceType.GetMethod("GetMultiProxy").ReturnType.GetMethod("CreateFromProxies")
                    .Invoke(null, new object[] { failedProxyCache, new[] { first, second } });
                return (IWebProxy)proxy;
            }

            protected override object Invoke(MethodInfo targetMethod, object[] args) =>
                targetMethod.Name switch
                {
                    "GetMultiProxy" => _multiProxy,
                    nameof(IWebProxy.IsBypassed) => false,
                    "get_Credentials" => null,
                    _ => throw new NotSupportedException(targetMethod.Name)
                };
        }
    }

    [SkipOnPlatform(TestPlatforms.Browser, "UseProxy not supported on Browser")]
    [SkipOnPlatform(TestPlatforms.Wasi, "UseProxy not supported on Wasi")]
    [SkipOnPlatform(TestPlatforms.Android, "The sync Send method is not supported on mobile platforms")]
    public sealed class SocksProxyTest_Http1_Sync : SocksProxyTest
    {
        public SocksProxyTest_Http1_Sync(ITestOutputHelper helper) : base(helper) { }
        protected override Version UseVersion => HttpVersion.Version11;
        protected override bool TestAsync => false;
    }

    [SkipOnPlatform(TestPlatforms.Browser, "UseProxy not supported on Browser")]
    [SkipOnPlatform(TestPlatforms.Wasi, "UseProxy not supported on Wasi")]
    public sealed class SocksProxyTest_Http2 : SocksProxyTest
    {
        public SocksProxyTest_Http2(ITestOutputHelper helper) : base(helper) { }
        protected override Version UseVersion => HttpVersion.Version20;
    }
}
