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

        [Theory]
        [InlineData("https", "PROXY 127.0.0.1:1", 1, "http://127.0.0.1:1/", null, null, "https://127.0.0.1:1/", null, null, 1)]
        [InlineData("https", "PROXY 127.0.0.1:80", 80, "http://127.0.0.1/", null, null, "https://127.0.0.1:80/", null, null, 1)]
        [InlineData("https", "PROXY 127.0.0.1:443", 443, "http://127.0.0.1:443/", null, null, "https://127.0.0.1/", null, null, 1)]
        [InlineData("http", "PROXY 127.0.0.1:8080", 8080, "http://127.0.0.1:8080/", null, null, "http://127.0.0.1:8080/", null, null, 1)]
        [InlineData("https", "PROXY 127.0.0.1:65535", 65535, "http://127.0.0.1:65535/", null, null, "https://127.0.0.1:65535/", null, null, 1)]
        [InlineData("https", "DIRECT", -1, null, null, null, null, null, null, 1)]
        [InlineData("http", "SOCKS 127.0.0.1:1080", 1080, "socks5://127.0.0.1:1080/", null, null, "socks5://127.0.0.1:1080/", null, null, 1)]
        [InlineData("https", "SOCKS 127.0.0.1:1080; PROXY 127.0.0.1:8080", 1080, "socks5://127.0.0.1:1080/", "http://127.0.0.1:8080/", null, "socks5://127.0.0.1:1080/", "https://127.0.0.1:8080/", null, 2)]
        [InlineData("https", "DIRECT; SOCKS 127.0.0.1:1080; PROXY 127.0.0.1:8080", -1, null, "socks5://127.0.0.1:1080/", "http://127.0.0.1:8080/", null, "socks5://127.0.0.1:1080/", "https://127.0.0.1:8080/", 3)]
        public void ProxyAutoConfiguration_PreservesProxyOrder(string targetScheme, string scriptResult, int expectedPort, string? expectedProxy1, string? expectedProxy2, string? expectedProxy3, string? expectedSystemProxy1, string? expectedSystemProxy2, string? expectedSystemProxy3, int expectedProxyCount)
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
                Assert.Equal(expectedProxyCount, pacProxyUris.Length);
                Assert.Equal(expectedProxy1, pacProxyUris.ElementAtOrDefault(0)?.AbsoluteUri);
                Assert.Equal(expectedProxy2, pacProxyUris.ElementAtOrDefault(1)?.AbsoluteUri);
                Assert.Equal(expectedProxy3, pacProxyUris.ElementAtOrDefault(2)?.AbsoluteUri);

                Uri?[] systemProxyUris = MacProxy.GetProxyList(proxies, url, isPacResult: false);
                Assert.Equal(expectedProxyCount, systemProxyUris.Length);
                Assert.Equal(expectedSystemProxy1, systemProxyUris.ElementAtOrDefault(0)?.AbsoluteUri);
                Assert.Equal(expectedSystemProxy2, systemProxyUris.ElementAtOrDefault(1)?.AbsoluteUri);
                Assert.Equal(expectedSystemProxy3, systemProxyUris.ElementAtOrDefault(2)?.AbsoluteUri);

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
