// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// ------------------------------------------------------------------------------
// Changes to this file must follow the https://aka.ms/api-review process.
// ------------------------------------------------------------------------------

namespace System.Net.Quic
{
    [System.FlagsAttribute]
    public enum QuicAbortDirection
    {
        Read = 1,
        Write = 2,
        Both = 3,
    }
    public sealed partial class QuicClientConnectionOptions : System.Net.Quic.QuicConnectionOptions
    {
        public QuicClientConnectionOptions() { }
        public System.Net.Security.SslClientAuthenticationOptions ClientAuthenticationOptions { get { throw null; } set { } }
        public System.Net.IPEndPoint? LocalEndPoint { get { throw null; } set { } }
        public System.Net.EndPoint RemoteEndPoint { get { throw null; } set { } }
    }
    public sealed partial class QuicConnection : System.IAsyncDisposable
    {
        internal QuicConnection() { }
        public System.ReadOnlyMemory<byte> ExportedKeyingMaterial { get { throw null; } }
        [Runtime.Versioning.SupportedOSPlatformGuard("windows")]
        [Runtime.Versioning.SupportedOSPlatformGuard("linux")]
        [Runtime.Versioning.SupportedOSPlatformGuard("osx")]
        public static bool IsSupported { get { throw null; } }
        public System.Net.IPEndPoint LocalEndPoint { get { throw null; } }
        public System.Net.Security.SslApplicationProtocol NegotiatedApplicationProtocol { get { throw null; } }
        [System.CLSCompliantAttribute(false)]
        public System.Net.Security.TlsCipherSuite NegotiatedCipherSuite { get { throw null; } }
        public System.Security.Authentication.SslProtocols SslProtocol { get { throw null; } }
        public System.Security.Cryptography.X509Certificates.X509Certificate? RemoteCertificate { get { throw null; } }
        public System.Net.IPEndPoint RemoteEndPoint { get { throw null; } }
        public string TargetHostName { get { throw null; } }
        public System.Threading.Tasks.ValueTask<System.Net.Quic.QuicStream> AcceptInboundStreamAsync(System.Threading.CancellationToken cancellationToken = default(System.Threading.CancellationToken)) { throw null; }
        public System.Threading.Tasks.ValueTask CloseAsync(long errorCode, System.Threading.CancellationToken cancellationToken = default(System.Threading.CancellationToken)) { throw null; }
        public static System.Threading.Tasks.ValueTask<System.Net.Quic.QuicConnection> ConnectAsync(System.Net.Quic.QuicClientConnectionOptions options, System.Threading.CancellationToken cancellationToken = default(System.Threading.CancellationToken)) { throw null; }
        public System.Threading.Tasks.ValueTask DisposeAsync() { throw null; }
        public System.Threading.Tasks.ValueTask<System.Net.Quic.QuicStream> OpenOutboundStreamAsync(System.Net.Quic.QuicStreamType type, System.Threading.CancellationToken cancellationToken = default(System.Threading.CancellationToken)) { throw null; }
        public override string ToString() { throw null; }
    }
    public abstract partial class QuicConnectionOptions
    {
        internal QuicConnectionOptions() { }
        public long DefaultCloseErrorCode { get { throw null; } set { } }
        public long DefaultStreamErrorCode { get { throw null; } set { } }
        public System.TimeSpan HandshakeTimeout { get { throw null; } set { } }
        public System.TimeSpan IdleTimeout { get { throw null; } set { } }
        public System.Net.Quic.QuicReceiveWindowSizes InitialReceiveWindowSizes { get { throw null; } set { } }
        public System.TimeSpan KeepAliveInterval { get { throw null; } set { } }
        public int MaxInboundBidirectionalStreams { get { throw null; } set { } }
        public int MaxInboundUnidirectionalStreams { get { throw null; } set { } }
        public System.Action<System.Net.Quic.QuicConnection, System.Net.Quic.QuicStreamCapacityChangedArgs>? StreamCapacityCallback { get { throw null; } set { } }
        public System.Net.Quic.QuicTlsExporterOptions? TlsExporterOptions { get { throw null; } set { } }
    }
    public enum QuicError
    {
        Success = 0,
        InternalError = 1,
        ConnectionAborted = 2,
        StreamAborted = 3,
        ConnectionTimeout = 6,
        ConnectionRefused = 8,
        VersionNegotiationError = 9,
        ConnectionIdle = 10,
        OperationAborted = 12,
        AlpnInUse = 13,
        TransportError = 14,
        CallbackError = 15,
    }
    public sealed partial class QuicException : System.IO.IOException
    {
        public QuicException(System.Net.Quic.QuicError error, long? applicationErrorCode, string message) { }
        public long? ApplicationErrorCode { get { throw null; } }
        public System.Net.Quic.QuicError QuicError { get { throw null; } }
        public long? TransportErrorCode { get { throw null; } }
    }
    public sealed partial class QuicListener : System.IAsyncDisposable
    {
        internal QuicListener() { }
        [Runtime.Versioning.SupportedOSPlatformGuard("windows")]
        [Runtime.Versioning.SupportedOSPlatformGuard("linux")]
        [Runtime.Versioning.SupportedOSPlatformGuard("osx")]
        public static bool IsSupported { get { throw null; } }
        public System.Net.IPEndPoint LocalEndPoint { get { throw null; } }
        public System.Threading.Tasks.ValueTask<System.Net.Quic.QuicConnection> AcceptConnectionAsync(System.Threading.CancellationToken cancellationToken = default(System.Threading.CancellationToken)) { throw null; }
        public System.Threading.Tasks.ValueTask DisposeAsync() { throw null; }
        public static System.Threading.Tasks.ValueTask<System.Net.Quic.QuicListener> ListenAsync(System.Net.Quic.QuicListenerOptions options, System.Threading.CancellationToken cancellationToken = default(System.Threading.CancellationToken)) { throw null; }
        public override string ToString() { throw null; }
    }
    public sealed partial class QuicListenerOptions
    {
        public QuicListenerOptions() { }
        public System.Collections.Generic.List<System.Net.Security.SslApplicationProtocol> ApplicationProtocols { get { throw null; } set { } }
        public System.Func<System.Net.Quic.QuicConnection, System.Net.Security.SslClientHelloInfo, System.Threading.CancellationToken, System.Threading.Tasks.ValueTask<System.Net.Quic.QuicServerConnectionOptions>> ConnectionOptionsCallback { get { throw null; } set { } }
        public int ListenBacklog { get { throw null; } set { } }
        public System.Net.IPEndPoint ListenEndPoint { get { throw null; } set { } }
    }
    public sealed partial class QuicReceiveWindowSizes
    {
        public QuicReceiveWindowSizes() { }
        public int Connection { get { throw null; } set { } }
        public int LocallyInitiatedBidirectionalStream { get { throw null; } set { } }
        public int RemotelyInitiatedBidirectionalStream { get { throw null; } set { } }
        public int UnidirectionalStream { get { throw null; } set { } }
    }
    public sealed partial class QuicServerConnectionOptions : System.Net.Quic.QuicConnectionOptions
    {
        public QuicServerConnectionOptions() { }
        public System.Net.Security.SslServerAuthenticationOptions ServerAuthenticationOptions { get { throw null; } set { } }
    }
    public sealed partial class QuicStream : System.IO.Stream
    {
        internal QuicStream() { }
        public const byte DefaultPriority = (byte)127;
        public override bool CanRead { get { throw null; } }
        public override bool CanSeek { get { throw null; } }
        public override bool CanTimeout { get { throw null; } }
        public override bool CanWrite { get { throw null; } }
        public long Id { get { throw null; } }
        public override long Length { get { throw null; } }
        public override long Position { get { throw null; } set { } }
        public byte Priority { get { throw null; } set { } }
        public System.Threading.Tasks.Task ReadsClosed { get { throw null; } }
        public override int ReadTimeout { get { throw null; } set { } }
        public System.Net.Quic.QuicStreamType Type { get { throw null; } }
        public System.Threading.Tasks.Task WritesClosed { get { throw null; } }
        public override int WriteTimeout { get { throw null; } set { } }
        public void Abort(System.Net.Quic.QuicAbortDirection abortDirection, long errorCode) { }
        public override System.IAsyncResult BeginRead(byte[] buffer, int offset, int count, System.AsyncCallback? callback, object? state) { throw null; }
        public override System.IAsyncResult BeginWrite(byte[] buffer, int offset, int count, System.AsyncCallback? callback, object? state) { throw null; }
        public void CompleteWrites() { }
        protected override void Dispose(bool disposing) { }
        public override System.Threading.Tasks.ValueTask DisposeAsync() { throw null; }
        public override int EndRead(System.IAsyncResult asyncResult) { throw null; }
        public override void EndWrite(System.IAsyncResult asyncResult) { }
        public override void Flush() { }
        public override System.Threading.Tasks.Task FlushAsync(System.Threading.CancellationToken cancellationToken = default(System.Threading.CancellationToken)) { throw null; }
        public override int Read(byte[] buffer, int offset, int count) { throw null; }
        public override int Read(System.Span<byte> buffer) { throw null; }
        public override System.Threading.Tasks.Task<int> ReadAsync(byte[] buffer, int offset, int count, System.Threading.CancellationToken cancellationToken = default(System.Threading.CancellationToken)) { throw null; }
        public override System.Threading.Tasks.ValueTask<int> ReadAsync(System.Memory<byte> buffer, System.Threading.CancellationToken cancellationToken = default(System.Threading.CancellationToken)) { throw null; }
        public override int ReadByte() { throw null; }
        public override long Seek(long offset, System.IO.SeekOrigin origin) { throw null; }
        public override void SetLength(long value) { }
        public override string ToString() { throw null; }
        public override void Write(byte[] buffer, int offset, int count) { }
        public override void Write(System.ReadOnlySpan<byte> buffer) { }
        public override System.Threading.Tasks.Task WriteAsync(byte[] buffer, int offset, int count, System.Threading.CancellationToken cancellationToken = default(System.Threading.CancellationToken)) { throw null; }
        public System.Threading.Tasks.ValueTask WriteAsync(System.ReadOnlyMemory<byte> buffer, bool completeWrites, System.Threading.CancellationToken cancellationToken = default(System.Threading.CancellationToken)) { throw null; }
        public override System.Threading.Tasks.ValueTask WriteAsync(System.ReadOnlyMemory<byte> buffer, System.Threading.CancellationToken cancellationToken = default(System.Threading.CancellationToken)) { throw null; }
        public override void WriteByte(byte value) { }
    }
    public readonly partial struct QuicStreamCapacityChangedArgs
    {
        private readonly object _dummy;
        private readonly int _dummyPrimitive;
        public int BidirectionalIncrement { get { throw null; } init { } }
        public int UnidirectionalIncrement { get { throw null; } init { } }
    }
    public enum QuicStreamType
    {
        Unidirectional = 0,
        Bidirectional = 1,
    }
    public sealed partial class QuicTlsExporterOptions
    {
        public QuicTlsExporterOptions(string label, int outputLength, System.ReadOnlySpan<byte> context = default(System.ReadOnlySpan<byte>)) { }
        public System.ReadOnlyMemory<byte> Context { get { throw null; } }
        public string Label { get { throw null; } }
        public int OutputLength { get { throw null; } }
    }
}
