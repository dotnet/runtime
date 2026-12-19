// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.DotNet.XUnitExtensions;
using Xunit;

namespace System.Net.Tests
{
    public class WebProxyTest
    {
        public static IEnumerable<object[]> Ctor_ExpectedPropertyValues_MemberData()
        {
            yield return new object[] { new WebProxy(), null, false, false, Array.Empty<string>(), null };

            yield return new object[] { new WebProxy("http://anything"), new Uri("http://anything"), false, false, Array.Empty<string>(), null };
            yield return new object[] { new WebProxy("http://anything:42"), new Uri("http://anything:42"), false, false, Array.Empty<string>(), null };
            yield return new object[] { new WebProxy("anything:42"), new Uri("http://anything:42"), false, false, Array.Empty<string>(), null };
            yield return new object[] { new WebProxy("anything", 42), new Uri("http://anything:42"), false, false, Array.Empty<string>(), null };
            yield return new object[] { new WebProxy("http://anything", 42), new Uri("http://anything:42"), false, false, Array.Empty<string>(), null };
            yield return new object[] { new WebProxy("http://anything:123", 42), new Uri("http://anything:42"), false, false, Array.Empty<string>(), null };
            yield return new object[] { new WebProxy("socks5://anything", 42), new Uri("socks5://anything:42"), false, false, Array.Empty<string>(), null };
            yield return new object[] { new WebProxy(new Uri("http://anything")), new Uri("http://anything"), false, false, Array.Empty<string>(), null };

            yield return new object[] { new WebProxy("http://anything", true), new Uri("http://anything"), false, true, Array.Empty<string>(), null };
            yield return new object[] { new WebProxy(new Uri("http://anything"), true), new Uri("http://anything"), false, true, Array.Empty<string>(), null };

            yield return new object[] { new WebProxy("http://anything.com", true, new[] { ".*.com" }), new Uri("http://anything.com"), false, true, new[] { ".*.com" }, null };
            yield return new object[] { new WebProxy(new Uri("http://anything.com"), true, new[] { ".*.com" }), new Uri("http://anything.com"), false, true, new[] { ".*.com" }, null };

            var c = new DummyCredentials();
            yield return new object[] { new WebProxy("http://anything.com", true, new[] { ".*.com" }, c), new Uri("http://anything.com"), false, true, new[] { ".*.com" }, c };
            yield return new object[] { new WebProxy(new Uri("http://anything.com"), true, new[] { ".*.com" }, c), new Uri("http://anything.com"), false, true, new[] { ".*.com" }, c };
        }

        [Theory]
        [MemberData(nameof(Ctor_ExpectedPropertyValues_MemberData))]
        public static void WebProxy_Ctor_ExpectedPropertyValues(
            WebProxy p, Uri address, bool useDefaultCredentials, bool bypassLocal, string[] bypassedAddresses, ICredentials creds)
        {
            Assert.Equal(address, p.Address);
            Assert.Equal(useDefaultCredentials, p.UseDefaultCredentials);
            Assert.Equal(bypassLocal, p.BypassProxyOnLocal);
            Assert.Equal(bypassedAddresses, p.BypassList);
            Assert.Equal(bypassedAddresses, p.BypassArrayList.Cast<string>().ToArray());
            Assert.Equal(creds, p.Credentials);
        }

        [Fact]
        public static void WebProxy_BypassList_Roundtrip()
        {
            var p = new WebProxy();
            Assert.Empty(p.BypassList);
            Assert.Empty(p.BypassArrayList);

            string[] strings;

            strings = new string[] { "hello", "world" };
            p.BypassList = strings;
            Assert.Equal(strings, p.BypassList);
            Assert.Equal(strings, p.BypassArrayList.Cast<string>().ToArray());

            strings = new string[] { "hello" };
            p.BypassList = strings;
            Assert.Equal(strings, p.BypassList);
            Assert.Equal(strings, p.BypassArrayList.Cast<string>().ToArray());

            strings = null;
            p.BypassList = strings;
            Assert.Empty(p.BypassList);
            Assert.Empty(p.BypassArrayList);
        }

        [Fact]
        public static void WebProxy_UseDefaultCredentials_Roundtrip()
        {
            var p = new WebProxy();
            Assert.False(p.UseDefaultCredentials);
            Assert.Null(p.Credentials);

            p.UseDefaultCredentials = true;
            Assert.True(p.UseDefaultCredentials);
            Assert.NotNull(p.Credentials);

            p.UseDefaultCredentials = false;
            Assert.False(p.UseDefaultCredentials);
            Assert.Null(p.Credentials);
        }

        [Fact]
        public static void WebProxy_BypassProxyOnLocal_Roundtrip()
        {
            var p = new WebProxy();
            Assert.False(p.BypassProxyOnLocal);

            p.BypassProxyOnLocal = true;
            Assert.True(p.BypassProxyOnLocal);

            p.BypassProxyOnLocal = false;
            Assert.False(p.BypassProxyOnLocal);
        }

        [Fact]
        public static void WebProxy_Address_Roundtrip()
        {
            var p = new WebProxy();
            Assert.Null(p.Address);

            p.Address = new Uri("http://hello");
            Assert.Equal(new Uri("http://hello"), p.Address);

            p.Address = null;
            Assert.Null(p.Address);
        }

        [Fact]
        public static void WebProxy_InvalidArgs_Throws()
        {
            var p = new WebProxy();
            AssertExtensions.Throws<ArgumentNullException>("destination", () => p.GetProxy(null));
            AssertExtensions.Throws<ArgumentNullException>("host", () => p.IsBypassed(null));
            Assert.ThrowsAny<ArgumentException>(() => p.BypassList = new string[] { "*.com" });
        }

        [Fact]
        public static void WebProxy_InvalidBypassUrl_AddedDirectlyToList_SilentlyEaten()
        {
            var p = new WebProxy("http://bing.com");
            p.BypassArrayList.Add("*.com");
            p.IsBypassed(new Uri("http://microsoft.com")); // exception should be silently eaten
        }

        [Fact]
        public static void WebProxy_BypassUrl_BypassArrayListChangedDirectly_IsBypassedAsExpected()
        {
            var p = new WebProxy("http://microsoft.com", BypassOnLocal: false);
            Assert.False(p.IsBypassed(new Uri("http://bing.com")));

            p.BypassArrayList.Add("bing");
            Assert.True(p.IsBypassed(new Uri("http://bing.com")));

            p.BypassArrayList.Remove("bing");
            Assert.False(p.IsBypassed(new Uri("http://bing.com")));

            p.BypassArrayList.AddRange(new[] { "dot.net" });
            Assert.True(p.IsBypassed(new Uri("http://dot.net")));

            p.BypassArrayList.InsertRange(0, new[] { "bing" });
            Assert.True(p.IsBypassed(new Uri("http://bing.com")));

            p.BypassArrayList.SetRange(0, new[] { "example", "microsoft" });
            Assert.True(p.IsBypassed(new Uri("http://example.com")));
            Assert.True(p.IsBypassed(new Uri("http://microsoft.com")));
            Assert.False(p.IsBypassed(new Uri("http://bing.com")));
            Assert.False(p.IsBypassed(new Uri("http://dot.net")));

            p.BypassArrayList.Clear();
            Assert.False(p.IsBypassed(new Uri("http://example.com")));
            Assert.False(p.IsBypassed(new Uri("http://microsoft.com")));

            p.BypassArrayList.Insert(0, "bing");
            p.BypassArrayList.Insert(1, "example");
            Assert.True(p.IsBypassed(new Uri("http://bing.com")));
            Assert.True(p.IsBypassed(new Uri("http://example.com")));

            p.BypassArrayList.RemoveAt(0);
            Assert.False(p.IsBypassed(new Uri("http://bing.com")));
            Assert.True(p.IsBypassed(new Uri("http://example.com")));

            p.BypassArrayList.RemoveRange(0, 1);
            Assert.False(p.IsBypassed(new Uri("http://example.com")));
        }

        [Fact]
        public static void WebProxy_BypassList_DoesntContainUrl_NotBypassed()
        {
            var p = new WebProxy("http://microsoft.com");
            Assert.Equal(new Uri("http://microsoft.com"), p.GetProxy(new Uri("http://bing.com")));
        }

        [Fact]
        public static void WebProxy_BypassList_ContainsUrl_IsBypassed()
        {
            var p = new WebProxy("http://microsoft.com", false, new[] { "hello", "bing.*", "world" });
            Assert.Equal(new Uri("http://bing.com"), p.GetProxy(new Uri("http://bing.com")));
        }

        public static IEnumerable<object[]> BypassOnLocal_MemberData()
        {
            // Local

            yield return new object[] { new Uri($"http://nodotinhostname"), true };
            yield return new object[] { new Uri($"http://{Guid.NewGuid():N}"), true };
            // A non-ASCII hostname without a separator stays local; its IDN form gains no dot.
            yield return new object[] { new Uri("http://b\u00FCcher"), true };
            foreach (IPAddress address in Dns.GetHostEntryAsync(Dns.GetHostName()).GetAwaiter().GetResult().AddressList)
            {
                if (address.AddressFamily == AddressFamily.InterNetwork)
                {
                    Uri uri;
                    try { uri = new Uri($"http://{address}"); }
                    catch (UriFormatException) { continue; }

                    yield return new object[] { uri, true };
                }
            }

            string domain = IPGlobalProperties.GetIPGlobalProperties().DomainName;
            if (!string.IsNullOrWhiteSpace(domain))
            {
                Uri uri = null;
                try { uri = new Uri($"http://{Guid.NewGuid():N}.{domain}"); }
                catch (UriFormatException) { }

                if (uri != null)
                {
                    yield return new object[] { uri, true };
                }
            }

            // Non-local

            yield return new object[] { new Uri($"http://{Guid.NewGuid():N}.com"), false };
            yield return new object[] { new Uri($"http://{IPAddress.None}"), false };

            // Hosts with non-ASCII dot separators that IDN maps to '.' (ideographic full stop U+3002,
            // fullwidth full stop U+FF0E, halfwidth ideographic full stop U+FF61) are not local.
            yield return new object[] { new Uri($"http://{Guid.NewGuid():N}\u3002com"), false };
            yield return new object[] { new Uri($"http://{Guid.NewGuid():N}\uFF0Ecom"), false };
            yield return new object[] { new Uri($"http://{Guid.NewGuid():N}\uFF61com"), false };
        }

        [ActiveIssue("https://github.com/dotnet/runtime/issues/23428", TestPlatforms.AnyUnix)]
        [Theory]
        [MemberData(nameof(BypassOnLocal_MemberData))]
        public static void WebProxy_BypassOnLocal_MatchesExpected(Uri destination, bool isLocal)
        {
            Uri proxyUri = new Uri("http://microsoft.com");

            try
            {
                Assert.Equal(isLocal, new WebProxy(proxyUri, true).IsBypassed(destination));
                Assert.False(new WebProxy(proxyUri, false).IsBypassed(destination));

                Assert.Equal(isLocal ? destination : proxyUri, new WebProxy(proxyUri, true).GetProxy(destination));
                Assert.Equal(proxyUri, new WebProxy(proxyUri, false).GetProxy(destination));
            }
            catch (SocketException exception)
            {
                // On Unix, getaddrinfo returns host not found, if all the machine discovery settings on the local network
                // is turned off. Hence dns lookup for it's own hostname fails.
                Assert.Equal(SocketError.HostNotFound, exception.SocketErrorCode);
                Assert.Throws<SocketException>(() => Dns.GetHostEntryAsync(Dns.GetHostName()).GetAwaiter().GetResult());
                Assert.True(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS());
            }
        }

        [Fact]
        public static void WebProxy_BypassOnLocal_SpecialCases()
        {
            Assert.True(new WebProxy().IsBypassed(new Uri("http://anything.com")));
            Assert.True(new WebProxy((string)null).IsBypassed(new Uri("http://anything.com")));
            Assert.True(new WebProxy((Uri)null).IsBypassed(new Uri("http://anything.com")));
            Assert.True(new WebProxy("microsoft", BypassOnLocal: true).IsBypassed(new Uri($"http://{IPAddress.Loopback}")));
        }

        [Fact]
        public static void WebProxy_BypassOnLocal_ConfiguredToNotBypassLocal()
        {
            Assert.False(new WebProxy("microsoft", BypassOnLocal: false).IsBypassed(new Uri($"http://{IPAddress.Loopback}")));
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsAndroid))]
        public static void WebProxy_BypassOnLocal_BypassesNonLoopbackInterfaceAddress()
        {
            string hostName = Dns.GetHostName();
            bool hasTrailingDot = hostName.Equals("localhost.", StringComparison.OrdinalIgnoreCase);
            if (!hostName.Equals("localhost", StringComparison.OrdinalIgnoreCase) && !hasTrailingDot)
            {
                throw new SkipTestException("The machine's host name is neither 'localhost' nor 'localhost.'.");
            }

            IPAddress address = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Select(a => a.Address)
                .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a));

            if (address is null)
            {
                throw new SkipTestException("No active non-loopback IPv4 interface is available.");
            }

            if (hasTrailingDot)
            {
                try
                {
                    Assert.Contains(address, Dns.GetHostEntry("").AddressList);
                }
                catch (SocketException)
                {
                    throw new SkipTestException("The machine's host name does not resolve directly.");
                }
            }

            Uri destination = new Uri($"http://{address}");
            var proxy = new WebProxy("http://proxy.example", BypassOnLocal: true);
            Assert.True(proxy.IsBypassed(destination));
            Assert.Equal(destination, proxy.GetProxy(destination));
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsAndroid))]
        public static void WebProxy_BypassOnLocal_PreservesTrailingDotHostNameLookup()
        {
            string hostName = Dns.GetHostName();
            if (!hostName.Equals("localhost.", StringComparison.OrdinalIgnoreCase))
            {
                throw new SkipTestException("The machine's host name is not localhost with a trailing dot.");
            }

            IPAddress address = IPAddress.Parse("192.0.2.1");
            bool expected = Dns.GetHostEntry(hostName).AddressList.Contains(address);
            var proxy = new WebProxy("http://proxy.example", BypassOnLocal: true);
            Assert.Equal(expected, proxy.IsBypassed(new Uri($"http://{address}")));
        }

        [Theory]
        [InlineData("http://user:pass@host", "user", "pass")]
        [InlineData("http://user:pass@host:8080", "user", "pass")]
        [InlineData("socks5://user:pass@host:1080", "user", "pass")]
        [InlineData("socks5h://user:pass@host:1080", "user", "pass")]
        [InlineData("http://user@host", "user", "")]
        [InlineData("http://user%40name:p%40ss@host", "user@name", "p@ss")]
        [InlineData("http://user%3Aname:p%3Ass@host", "user:name", "p:ss")]
        [InlineData("http://user:p%25ss@host", "user", "p%ss")]
        public static void WebProxy_Ctor_CredentialsExtractedFromStringUri(string address, string expectedUser, string expectedPassword)
        {
            var proxy = new WebProxy(address);

            Assert.NotNull(proxy.Credentials);
            NetworkCredential credential = Assert.IsType<NetworkCredential>(proxy.Credentials);
            Assert.Equal(expectedUser, credential.UserName);
            Assert.Equal(expectedPassword, credential.Password);
        }

        [Theory]
        [InlineData("http://user:pass@host", "user", "pass")]
        [InlineData("socks5://user:pass@host:1080", "user", "pass")]
        [InlineData("http://user@host", "user", "")]
        public static void WebProxy_Ctor_CredentialsExtractedFromUriObject(string address, string expectedUser, string expectedPassword)
        {
            var proxy = new WebProxy(new Uri(address));

            Assert.NotNull(proxy.Credentials);
            NetworkCredential credential = Assert.IsType<NetworkCredential>(proxy.Credentials);
            Assert.Equal(expectedUser, credential.UserName);
            Assert.Equal(expectedPassword, credential.Password);
        }

        [Theory]
        [InlineData("http://host")]
        [InlineData("http://host:8080")]
        [InlineData("socks5://host:1080")]
        public static void WebProxy_Ctor_NoCredentialsInUri_CredentialsNull(string address)
        {
            var proxy = new WebProxy(address);
            Assert.Null(proxy.Credentials);
        }

        [Fact]
        public static void WebProxy_Ctor_ExplicitCredentialsTakePrecedence()
        {
            var explicitCreds = new NetworkCredential("explicit", "creds");
            var proxy = new WebProxy(new Uri("http://user:pass@host"), false, null, explicitCreds);

            Assert.Same(explicitCreds, proxy.Credentials);
        }

        [Fact]
        public static void WebProxy_Ctor_NullUri_CredentialsNull()
        {
            var proxy = new WebProxy((Uri?)null);
            Assert.Null(proxy.Credentials);
        }

        [Theory]
        [InlineData("http://user:pass@host", "user", "pass")]
        [InlineData("socks5://user:pass@host:1080", "user", "pass")]
        [InlineData("http://user@host", "user", "")]
        public static void WebProxy_AddressSetter_CredentialsExtractedFromUri(string address, string expectedUser, string expectedPassword)
        {
            var proxy = new WebProxy();
            proxy.Address = new Uri(address);

            Assert.NotNull(proxy.Credentials);
            NetworkCredential credential = Assert.IsType<NetworkCredential>(proxy.Credentials);
            Assert.Equal(expectedUser, credential.UserName);
            Assert.Equal(expectedPassword, credential.Password);
        }

        [Fact]
        public static void WebProxy_AddressSetter_NoCredentialsInUri_CredentialsUnchanged()
        {
            var proxy = new WebProxy();
            proxy.Address = new Uri("http://host:8080");
            Assert.Null(proxy.Credentials);
        }

        [Fact]
        public static void WebProxy_AddressSetter_OverridesExistingCredentialsWhenUriHasUserInfo()
        {
            var proxy = new WebProxy();
            proxy.Credentials = new NetworkCredential("old", "creds");
            proxy.Address = new Uri("http://new:creds@host");

            NetworkCredential credential = Assert.IsType<NetworkCredential>(proxy.Credentials);
            Assert.Equal("new", credential.UserName);
            Assert.Equal("creds", credential.Password);
        }

        [Fact]
        public static void WebProxy_AddressSetter_PreservesExistingCredentialsWhenUriHasNoUserInfo()
        {
            var existingCreds = new NetworkCredential("existing", "creds");
            var proxy = new WebProxy();
            proxy.Credentials = existingCreds;
            proxy.Address = new Uri("http://host:8080");

            Assert.Same(existingCreds, proxy.Credentials);
        }

        [Fact]
        public static void WebProxy_AddressSetter_NullClearsAddressButNotCredentials()
        {
            var proxy = new WebProxy("http://user:pass@host");
            Assert.NotNull(proxy.Credentials);

            proxy.Address = null;
            Assert.Null(proxy.Address);
            Assert.NotNull(proxy.Credentials);
        }

        [Fact]
        public static void WebProxy_GetDefaultProxy_NotSupported()
        {
#pragma warning disable 0618 // obsolete method
            Assert.Throws<PlatformNotSupportedException>(() => WebProxy.GetDefaultProxy());
#pragma warning restore 0618
        }

        private class DummyCredentials : ICredentials
        {
            public NetworkCredential GetCredential(Uri uri, string authType) => null;
        }
    }
}
