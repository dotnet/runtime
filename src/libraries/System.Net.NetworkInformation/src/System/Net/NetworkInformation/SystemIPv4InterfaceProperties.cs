// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace System.Net.NetworkInformation
{
    internal sealed class SystemIPv4InterfaceProperties : IPv4InterfaceProperties
    {
        // These are only valid for ipv4 interfaces.
        private readonly bool _haveWins;
        private readonly bool _dhcpEnabled;
        private readonly bool _routingEnabled;
        private readonly uint _index;
        private readonly uint _mtu;
        private bool _autoConfigEnabled;
        private bool _autoConfigActive;

        internal SystemIPv4InterfaceProperties(in Interop.IpHlpApi.IpAdapterAddresses ipAdapterAddresses)
        {
            _index = ipAdapterAddresses.index;
            _routingEnabled = HostInformationPal.GetEnableRouting();
            _dhcpEnabled = ((ipAdapterAddresses.flags & Interop.IpHlpApi.AdapterFlags.DhcpEnabled) != 0);
            _haveWins = (ipAdapterAddresses.firstWinsServerAddress != IntPtr.Zero);

            _mtu = ipAdapterAddresses.mtu;

            GetPerAdapterInfo(ipAdapterAddresses.index);
        }

        /// Only valid for Ipv4 Uses WINS for name resolution.
        public override bool UsesWins { get { return _haveWins; } }

        public override bool IsDhcpEnabled
        {
            get { return _dhcpEnabled; }
        }

        public override bool IsForwardingEnabled { get { return _routingEnabled; } }

        /// Auto configuration of an ipv4 address for a client on a network where a DHCP server isn't available.
        public override bool IsAutomaticPrivateAddressingEnabled
        {
            get
            {
                return _autoConfigEnabled;
            }
        }

        public override bool IsAutomaticPrivateAddressingActive
        {
            get
            {
                return _autoConfigActive;
            }
        }

        // Specifies the Maximum transmission unit in bytes. Uses GetIFEntry.
        // We cache this to be consistent across all platforms.
        public override int Mtu
        {
            get
            {
                return unchecked((int)_mtu);
            }
        }

        public override int Index
        {
            get
            {
                return (int)_index;
            }
        }

        private void GetPerAdapterInfo(uint index)
        {
            if (index != 0)
            {
                uint size = 0;

                uint result;
                // SAFETY: To be audited
                unsafe
                {
                    result = Interop.IpHlpApi.GetPerAdapterInfo(index, IntPtr.Zero, &size);
                }
                while (result == Interop.IpHlpApi.ERROR_BUFFER_OVERFLOW)
                {
                    // Now we allocate the buffer and read the network parameters.
                    IntPtr buffer = Marshal.AllocHGlobal((int)size);
                    try
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            result = Interop.IpHlpApi.GetPerAdapterInfo(index, buffer, &size);
                        }
                        if (result == Interop.IpHlpApi.ERROR_SUCCESS)
                        {
                            Interop.IpHlpApi.IpPerAdapterInfo* ipPerAdapterInfo = (Interop.IpHlpApi.IpPerAdapterInfo*)buffer;

                            // SAFETY: To be audited
                            unsafe
                            {
                                _autoConfigEnabled = ipPerAdapterInfo->autoconfigEnabled != 0;
                                _autoConfigActive = ipPerAdapterInfo->autoconfigActive != 0;
                            }
                        }
                    }
                    finally
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            Marshal.FreeHGlobal(buffer);
                        }
                    }
                }

                if (result != Interop.IpHlpApi.ERROR_SUCCESS)
                {
                    throw new NetworkInformationException((int)result);
                }
            }
        }
    }
}
