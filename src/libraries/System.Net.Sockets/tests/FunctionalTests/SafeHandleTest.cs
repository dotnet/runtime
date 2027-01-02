// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;
using Xunit;

namespace System.Net.Sockets.Tests
{
    public class SafeHandleTest
    {
        [Fact]
        public static void SafeHandle_NotIsInvalid()
        {
            using (var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
            {
                Assert.False(s.SafeHandle.IsInvalid);
            }
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.Windows | TestPlatforms.AnyUnix ^ TestPlatforms.Wasi)]
        public void SafeSocketHandle_CanUseInPInvoke()
        {
            const int AF_INET = 2;
            const int SOCK_STREAM = 1;

            using SafeSocketHandle handle = Socket(AF_INET, SOCK_STREAM, 0);
            Assert.NotNull(handle);
        }

        private static SafeSocketHandle Socket(int af, int type, int protocol)
        {
            // SAFETY: To be audited
            unsafe
            {
                return OperatingSystem.IsWindows() ?
                    SocketWindows(af, type, protocol) :
                    SocketUnix(af, type, protocol);
            }
        }

        [Fact]
        public void SetHandleAsInvalid_DoesNotRelease()
        {
            // Transfer ownership to other SafeSocketHandle instance.
            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            IntPtr rawHandle = socket.SafeHandle.DangerousGetHandle();
            using var newOwner = new SafeSocketHandle(rawHandle, ownsHandle: true);
            socket.SafeHandle.SetHandleAsInvalid();

            // Close the original socket. The OS handle must not be released due to calling SetHandleAsInvalid.
            socket.Dispose();

            // Verify the handle is still usable.
            using var newSocket = new Socket(newOwner);
            newSocket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        }

        [DllImport("ws2_32.dll", EntryPoint = "socket")]
        private static extern unsafe SafeSocketHandle SocketWindows(int af, int type, int protocol);

        [DllImport("libc", EntryPoint = "socket")]
        private static extern unsafe SafeSocketHandle SocketUnix(int af, int type, int protocol);
    }
}
