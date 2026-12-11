// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Net;
using Microsoft.Win32.SafeHandles;
using static Interop.CoreFoundation;
using static Interop.RunLoop;
using CFRunLoopRef = System.IntPtr;
using CFRunLoopSourceRef = System.IntPtr;

namespace System.Net.Http
{
    internal sealed class MacProxy : IMultiWebProxy
    {
        private readonly FailedProxyCache _failedProxyCache = new FailedProxyCache();

        public ICredentials? Credentials { get; set; }

        private static Uri GetProxyUri(string scheme, CFProxy proxy)
        {
            var uriBuilder = new UriBuilder(
                scheme,
                proxy.HostName,
                proxy.PortNumber);

            // TODO https://github.com/dotnet/runtime/issues/24799 - Credentials are not propagated

            return uriBuilder.Uri;
        }

        private static bool TryExecuteProxyAutoConfiguration(SafeCreateHandle cfurl, CFProxy proxy, string proxyType, out Uri?[] proxyUris)
        {
            Uri?[] result = Array.Empty<Uri?>();
            CFRunLoopRef runLoop = CFRunLoopGetCurrent();

            // Callback that will be called after executing the configuration script
            CFProxyAutoConfigurationResultCallback cb = (IntPtr client, IntPtr proxyListHandle, IntPtr error) =>
            {
                if (proxyListHandle != IntPtr.Zero)
                {
                    using var proxyList = new SafeCFArrayHandle(proxyListHandle, ownsHandle: false);
                    result = GetProxyList(proxyList, cfurl, isPacResult: true);
                }
                CFRunLoopStop(runLoop);
            };

            CFStreamClientContext clientContext = default;
            CFRunLoopSourceRef loopSource =
                proxyType == CFProxy.kCFProxyTypeAutoConfigurationURL ?
                CFNetworkExecuteProxyAutoConfigurationURL(proxy.AutoConfigurationURL, cfurl, cb, ref clientContext) :
                CFNetworkExecuteProxyAutoConfigurationScript(proxy.AutoConfigurationJavaScript, cfurl, cb, ref clientContext);

            using (var mode = CFStringCreateWithCString(typeof(MacProxy).FullName!))
            {
                IntPtr modeHandle = mode.DangerousGetHandle();
                CFRunLoopAddSource(runLoop, loopSource, modeHandle);
                CFRunLoopRunInMode(modeHandle, double.MaxValue, 0);
                CFRunLoopSourceInvalidate(loopSource);
            }

            GC.KeepAlive(cb);

            proxyUris = result;
            return result.Length > 0;
        }

        private static Uri?[] GetProxyList(Uri targetUri)
        {
            using SafeCFDictionaryHandle systemProxySettings = CFNetworkCopySystemProxySettings();
            using SafeCreateHandle cfurl = CFURLCreateWithString(targetUri.AbsoluteUri);
            using SafeCFArrayHandle proxies = CFNetworkCopyProxiesForURL(cfurl, systemProxySettings);
            return GetProxyList(proxies, cfurl, isPacResult: false);
        }

        internal static Uri?[] GetProxyList(SafeCFArrayHandle proxies, SafeCreateHandle cfurl, bool isPacResult)
        {
            var proxyUris = new List<Uri?>();
            long proxyCount = CFArrayGetCount(proxies);
            for (int i = 0; i < proxyCount; i++)
            {
                IntPtr proxyValue = CFArrayGetValueAtIndex(proxies, i);
                using var proxyDict = new SafeCFDictionaryHandle(proxyValue, ownsHandle: false);
                var proxy = new CFProxy(proxyDict);
                string? proxyType = proxy.ProxyType;

                if (proxyType == CFProxy.kCFProxyTypeHTTP)
                {
                    proxyUris.Add(GetProxyUri(Uri.UriSchemeHttp, proxy));
                    continue;
                }

                if (proxyType == CFProxy.kCFProxyTypeHTTPS)
                {
                    // PAC "PROXY" entries use kCFProxyTypeHTTPS for HTTPS targets, but still mean an HTTP proxy.
                    proxyUris.Add(GetProxyUri(isPacResult ? Uri.UriSchemeHttp : Uri.UriSchemeHttps, proxy));
                    continue;
                }

                if (proxyType == CFProxy.kCFProxyTypeSOCKS)
                {
                    proxyUris.Add(GetProxyUri("socks5", proxy));
                    continue;
                }

                if (proxyType == CFProxy.kCFProxyTypeNone)
                {
                    proxyUris.Add(null);
                    continue;
                }

                if (!isPacResult &&
                    proxyType is not null &&
                    (proxyType == CFProxy.kCFProxyTypeAutoConfigurationURL || proxyType == CFProxy.kCFProxyTypeAutoConfigurationJavaScript) &&
                    TryExecuteProxyAutoConfiguration(cfurl, proxy, proxyType, out Uri?[] pacProxyUris))
                {
                    proxyUris.AddRange(pacProxyUris);
                }
            }

            return proxyUris.ToArray();
        }

        public Uri? GetProxy(Uri targetUri)
        {
            Uri?[] proxyUris = GetProxyList(targetUri);
            return proxyUris.Length > 0 ? proxyUris[0] : null;
        }

        public MultiProxy GetMultiProxy(Uri targetUri) =>
            MultiProxy.CreateFromProxies(_failedProxyCache, GetProxyList(targetUri));

        public bool IsBypassed(Uri targetUri)
        {
            ArgumentNullException.ThrowIfNull(targetUri);

            Uri?[] proxyUris = GetProxyList(targetUri);
            foreach (Uri? proxyUri in proxyUris)
            {
                if (proxyUri is not null && !Equals(proxyUri, targetUri))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
