// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Xunit;

internal static partial class Interop
{
    internal static partial class Libraries
    {
        // The unit-test assembly also includes Windows interop for the proxy fakes.
        internal const string CoreFoundationLibrary = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
        internal const string CFNetworkLibrary = "/System/Library/Frameworks/CFNetwork.framework/CFNetwork";
    }
}

namespace System.Net.Http.Tests
{
    public partial class CFProxyTest
    {
        [LibraryImport(Interop.Libraries.CFNetworkLibrary)]
        private static partial SafeCFArrayHandle CFNetworkCopyProxiesForAutoConfigurationScript(
            SafeCreateHandle script, SafeCreateHandle targetUrl, out SafeCFErrorHandle error);

        [LibraryImport(Interop.Libraries.CoreFoundationLibrary)]
        private static unsafe partial SafeCFDataHandle CFDataCreate(IntPtr allocator, byte* bytes, nint length);

        [LibraryImport(Interop.Libraries.CoreFoundationLibrary)]
        private static partial SafeCFDictionaryHandle CFPropertyListCreateWithData(
            IntPtr allocator, SafeCFDataHandle data, nuint options, IntPtr format, out SafeCFErrorHandle error);

        [Fact]
        public unsafe void ManualSecureWebProxy_UsesHttpTransport()
        {
            ReadOnlySpan<byte> settings = """
                <?xml version="1.0" encoding="UTF-8"?>
                <plist version="1.0">
                <dict>
                    <key>HTTPSEnable</key><integer>1</integer>
                    <key>HTTPSProxy</key><string>127.0.0.1</string>
                    <key>HTTPSPort</key><integer>8080</integer>
                </dict>
                </plist>
                """u8;

            fixed (byte* bytes = settings)
            {
                using SafeCFDataHandle data = CFDataCreate(IntPtr.Zero, bytes, settings.Length);
                Assert.False(data.IsInvalid);
                using SafeCFDictionaryHandle proxySettings = CFPropertyListCreateWithData(IntPtr.Zero, data, 0, IntPtr.Zero, out SafeCFErrorHandle error);
                using (error)
                {
                    Assert.True(error.IsInvalid, Interop.CoreFoundation.GetErrorDescription(error));
                    Assert.False(proxySettings.IsInvalid);
                }

                using SafeCreateHandle url = Interop.CoreFoundation.CFURLCreateWithString("https://example.invalid/");
                using SafeCFArrayHandle proxies = Interop.CoreFoundation.CFNetworkCopyProxiesForURL(url, proxySettings);
                Assert.False(proxies.IsInvalid);
                Assert.Equal(1, Interop.CoreFoundation.CFArrayGetCount(proxies));
                using var dictionary = new SafeCFDictionaryHandle(
                    Interop.CoreFoundation.CFArrayGetValueAtIndex(proxies, 0), ownsHandle: false);
                Assert.Equal(Interop.CoreFoundation.CFProxy.kCFProxyTypeHTTPS, new Interop.CoreFoundation.CFProxy(dictionary).ProxyType);

                Uri? proxyUri = Assert.Single(MacProxy.GetProxyList(proxies, url, isPacResult: false));
                Assert.Equal(new Uri("http://127.0.0.1:8080/"), proxyUri);
            }
        }

        [Theory]
        [InlineData("https", "PROXY 127.0.0.1:1", 1, "http://127.0.0.1:1/")]
        [InlineData("https", "PROXY 127.0.0.1:80", 80, "http://127.0.0.1/")]
        [InlineData("https", "PROXY 127.0.0.1:443", 443, "http://127.0.0.1:443/")]
        [InlineData("http", "PROXY 127.0.0.1:8080", 8080, "http://127.0.0.1:8080/")]
        [InlineData("https", "PROXY 127.0.0.1:65535", 65535, "http://127.0.0.1:65535/")]
        [InlineData("https", "DIRECT", -1, new string?[] { null })]
        [InlineData("http", "SOCKS 127.0.0.1:1080", 1080, "socks5://127.0.0.1:1080/")]
        [InlineData("https", "SOCKS 127.0.0.1:1080; PROXY 127.0.0.1:8080", 1080, "socks5://127.0.0.1:1080/", "http://127.0.0.1:8080/")]
        [InlineData("https", "DIRECT; SOCKS 127.0.0.1:1080; PROXY 127.0.0.1:8080", -1, null, "socks5://127.0.0.1:1080/", "http://127.0.0.1:8080/")]
        public void ProxyAutoConfiguration_PreservesProxyOrder(string targetScheme, string scriptResult, int expectedPort, params string?[] expectedProxies)
        {
            using SafeCreateHandle url = Interop.CoreFoundation.CFURLCreateWithString($"{targetScheme}://example.invalid/");
            using SafeCreateHandle script = Interop.CoreFoundation.CFStringCreateWithCString(
                $"function FindProxyForURL(url, host) {{ return '{scriptResult}'; }}");
            using SafeCFArrayHandle proxies = CFNetworkCopyProxiesForAutoConfigurationScript(script, url, out SafeCFErrorHandle error);
            using (error)
            {
                Assert.True(error.IsInvalid, Interop.CoreFoundation.GetErrorDescription(error));
                Assert.False(proxies.IsInvalid);
                Assert.True(Interop.CoreFoundation.CFArrayGetCount(proxies) > 0);

                using SafeCFDictionaryHandle dictionary = new SafeCFDictionaryHandle(
                    Interop.CoreFoundation.CFArrayGetValueAtIndex(proxies, 0), ownsHandle: false);
                Interop.CoreFoundation.CFProxy proxy = new Interop.CoreFoundation.CFProxy(dictionary);
                Assert.Equal(expectedPort, proxy.PortNumber);

                Uri?[] pacProxyUris = MacProxy.GetProxyList(proxies, url, isPacResult: true);
                Assert.Equal(expectedProxies, pacProxyUris.Select(uri => uri?.AbsoluteUri));

                MultiProxy multiProxy = MultiProxy.CreateFromProxies(new FailedProxyCache(), pacProxyUris);
                for (int i = 0; i < pacProxyUris.Length; i++)
                {
                    Assert.True(multiProxy.ReadNext(out Uri? uri, out bool isFinalProxy));
                    Assert.Equal(pacProxyUris[i], uri);
                    Assert.Equal(i == pacProxyUris.Length - 1, isFinalProxy);
                }
                Assert.False(multiProxy.ReadNext(out _, out _));
            }
        }
    }
}
