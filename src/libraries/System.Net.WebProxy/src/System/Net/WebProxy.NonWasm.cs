// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.Serialization;
using System.Threading;

namespace System.Net
{
    public partial class WebProxy : IWebProxy, ISerializable
    {
        private static string? s_domainName;
        private static IPAddress[]? s_localAddresses;
        private static bool s_networkChangeRegistered;

        private static bool IsLocal(Uri host)
        {
            if (host.IsLoopback)
            {
                return true;
            }

            // Use IdnHost rather than Host so that any non-ASCII dot separators (e.g. U+3002) are normalized to '.'.
            string hostString = host.IdnHost;

            if (IPAddress.TryParse(hostString, out IPAddress? hostAddress))
            {
                EnsureNetworkChangeRegistration();
                IPAddress[]? localAddresses = s_localAddresses;
                if (localAddresses is null)
                {
                    string hostName = Dns.GetHostName();
                    if (OperatingSystem.IsAndroid() &&
                        (hostName.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                         hostName.Equals("localhost.", StringComparison.OrdinalIgnoreCase)))
                    {
                        // The empty-name lookup distinguishes the local machine from the loopback name.
                        try
                        {
                            localAddresses = Dns.GetHostEntry("").AddressList;
                        }
                        catch (SocketException) when (hostName.EndsWith('.'))
                        {
                            // A failed fully qualified lookup falls back to the relative name.
                            localAddresses = Dns.GetHostEntry("localhost").AddressList;
                        }
                    }
                    else
                    {
                        localAddresses = Dns.GetHostEntry(hostName).AddressList;
                    }
                    s_localAddresses = localAddresses;
                }

                return Array.IndexOf(localAddresses, hostAddress) >= 0;
            }

            // No dot?  Local.
            int dot = hostString.IndexOf('.');
            if (dot == -1)
            {
                return true;
            }

            // If it matches the primary domain, it's local (whether or not the hostname matches).
            EnsureNetworkChangeRegistration();
            string local = s_domainName ??= "." + IPGlobalProperties.GetIPGlobalProperties().DomainName;
            return hostString.AsSpan(dot).Equals(local, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Ensures we've registered with NetworkChange to clear out statically-cached state upon a network change notification.</summary>
        private static void EnsureNetworkChangeRegistration()
        {
            if (!s_networkChangeRegistered)
            {
                Register();

                static void Register()
                {
                    if (Interlocked.Exchange(ref s_networkChangeRegistered, true))
                    {
                        return;
                    }

                    // Clear out cached state when we get notification of a network-related change.
                    NetworkChange.NetworkAddressChanged += (s, e) =>
                    {
                        s_domainName = null;
                        s_localAddresses = null;
                    };
                    NetworkChange.NetworkAvailabilityChanged += (s, e) =>
                    {
                        s_domainName = null;
                        s_localAddresses = null;
                    };
                }
            }
        }
    }
}
