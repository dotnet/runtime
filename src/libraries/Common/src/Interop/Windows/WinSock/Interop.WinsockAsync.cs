// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

internal static partial class Interop
{
    internal static partial class Winsock
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct ControlData
        {
            internal UIntPtr length;
            internal uint level;
            internal uint type;
            internal uint address;
            internal uint index;
        }

        internal const int IPv6AddressLength = 16;

        [StructLayout(LayoutKind.Sequential)]
        internal struct ControlDataIPv6
        {
            internal UIntPtr length;
            internal uint level;
            internal uint type;
            internal AddressBuffer address;
            internal uint index;

            [InlineArray(IPv6AddressLength)]
            internal struct AddressBuffer
            {
                private byte _element0;
            }
        }

        // Flags equivalent to winsock TRANSMIT_PACKETS_ELEMENT flags
        //    #define TP_ELEMENT_MEMORY   1
        //    #define TP_ELEMENT_FILE     2
        //    #define TP_ELEMENT_EOP      4
        [Flags]
        internal enum TransmitPacketsElementFlags : uint
        {
            None = 0x00,
            Memory = 0x01,
            File = 0x02,
            EndOfPacket = 0x04
        }

        // Structure equivalent to TRANSMIT_PACKETS_ELEMENT
        //
        // typedef struct _TRANSMIT_PACKETS_ELEMENT {
        //     ULONG dwElFlags;
        //     ULONG cLength;
        //     union {
        //         struct {
        //             LARGE_INTEGER nFileOffset;
        //             HANDLE hFile;
        //         };
        //         PVOID pBuffer;
        //     }
        //  };
        // } TRANSMIT_PACKETS_ELEMENT;
        [StructLayout(LayoutKind.Explicit)]
        internal struct TransmitPacketsElement
        {
            /// <safety>The field overlaps no other field in the explicit layout, so accessing it cannot reinterpret another field's data.</safety>
            [System.Runtime.InteropServices.FieldOffset(0)]
            internal safe TransmitPacketsElementFlags flags;
            /// <safety>The field overlaps no other field in the explicit layout, so accessing it cannot reinterpret another field's data.</safety>
            [System.Runtime.InteropServices.FieldOffset(4)]
            internal safe uint length;
            /// <safety>The field overlaps only integer or floating-point data, so any bit pattern is a valid value and the overlap cannot forge a managed reference.</safety>
            [System.Runtime.InteropServices.FieldOffset(8)]
            internal safe long fileOffset;
            /// <safety>The field overlaps only integer or floating-point data, so any bit pattern is a valid value and the overlap cannot forge a managed reference.</safety>
            [System.Runtime.InteropServices.FieldOffset(8)]
            internal safe IntPtr buffer;
            /// <safety>The field overlaps no other field in the explicit layout, so accessing it cannot reinterpret another field's data.</safety>
            [System.Runtime.InteropServices.FieldOffset(16)]
            internal safe IntPtr fileHandle;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct WSAMsg
        {
            internal IntPtr socketAddress;
            internal uint addressLength;
            internal IntPtr buffers;
            internal uint count;
            internal WSABuffer controlBuffer;
            internal SocketFlags flags;
        }
    }
}
