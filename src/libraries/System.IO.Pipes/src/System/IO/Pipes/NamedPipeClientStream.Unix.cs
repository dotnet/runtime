// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security;
using System.Security.Principal;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace System.IO.Pipes
{
    /// <summary>
    /// Named pipe client. Use this to open the client end of a named pipes created with
    /// NamedPipeServerStream.
    /// </summary>
    public sealed partial class NamedPipeClientStream : PipeStream
    {
        [System.Runtime.Versioning.SupportedOSPlatform("windows")]
        public NamedPipeClientStream(string serverName, string pipeName, PipeAccessRights desiredAccessRights,
            PipeOptions options, TokenImpersonationLevel impersonationLevel, HandleInheritability inheritability)
            : base(PipeDirection.InOut, 0)
        {
            throw new PlatformNotSupportedException(SR.PlatformNotSupported_PipeAccessRights);
        }

        private static int AccessRightsFromDirection(PipeDirection _) => 0;

        private bool TryConnect(int _ /* timeout */)
        {
            // timeout isn't used as Connect will be very fast,
            // either succeeding immediately if the server is listening or failing
            // immediately if it isn't.  The only delay will be between the time the server
            // has called Bind and Listen, with the latter immediately following the former.

            // If the socket file doesn't exist yet, skip the socket allocation and
            // Connect call that would throw a SocketException.  Only ENOENT (not found)
            // is short-circuited; permission errors and other conditions still reach
            // socket.Connect so they surface their specific exceptions.
            // TOCTOU note: the file could appear between this check and the next retry
            // iteration, but ConnectInternal's polling loop handles that naturally.
            // SAFETY: To be audited
            unsafe
            {
                if (Interop.Sys.Stat(_normalizedPipePath!, out Interop.Sys.FileStatus _) != 0 &&
                    Interop.Sys.GetLastErrorInfo().Error == Interop.Error.ENOENT)
                {
                    return false;
                }
            }

            var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            try
            {
                socket.Connect(new UnixDomainSocketEndPoint(_normalizedPipePath!));
                ConfigureSocket(socket, _direction, 0, 0, _inheritability);
            }
            catch (SocketException e)
            {
                socket.Dispose();

                switch (e.SocketErrorCode)
                {
                    // Retryable errors
                    case SocketError.AddressAlreadyInUse:
                    case SocketError.AddressNotAvailable:
                    case SocketError.ConnectionRefused:
                        return false;

                    // Non-retryable errors
                    default:
                        throw;
                }
            }

            var clientHandle = new SafePipeHandle(socket);
            try
            {
                ValidateRemotePipeUser(clientHandle);
            }
            catch (Exception)
            {
                clientHandle.Dispose();
                throw;
            }

            InitializeHandle(clientHandle, isExposed: false, isAsync: (_pipeOptions & PipeOptions.Asynchronous) != 0);
            State = PipeState.Connected;
            return true;
        }

        [SupportedOSPlatform("windows")]
        public int NumberOfServerInstances
        {
            get
            {
                CheckPipePropertyOperations();
                throw new PlatformNotSupportedException(); // no way to determine this accurately
            }
        }

        public override int InBufferSize
        {
            get
            {
                CheckPipePropertyOperations();
                if (!CanRead) throw new NotSupportedException(SR.NotSupported_UnreadableStream);
                return InternalHandle?.GetSocketBufferSize(SocketOptionName.ReceiveBuffer) ?? 0;
            }
        }

        public override int OutBufferSize
        {
            get
            {
                CheckPipePropertyOperations();
                if (!CanWrite) throw new NotSupportedException(SR.NotSupported_UnwritableStream);
                return InternalHandle?.GetSocketBufferSize(SocketOptionName.SendBuffer) ?? 0;
            }
        }

        private void ValidateRemotePipeUser(SafePipeHandle handle)
        {
            if (!IsCurrentUserOnly)
                return;

            uint userId;
            uint serverOwner;
            // SAFETY: To be audited
            unsafe
            {
                userId = Interop.Sys.GetEUid();
                if (Interop.Sys.GetPeerID(handle, out serverOwner) == -1)
                {
                    throw CreateExceptionForLastError();
                }
            }

            if (userId != serverOwner)
            {
                throw new UnauthorizedAccessException(SR.UnauthorizedAccess_NotOwnedByCurrentUser);
            }
        }
    }
}
