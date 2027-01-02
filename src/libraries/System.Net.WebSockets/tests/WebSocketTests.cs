// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.IO;
using System.Net.Http.Functional.Tests;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace System.Net.WebSockets.Tests
{
    public sealed class WebSocketTests : WebSocketCreateTest
    {
        protected override WebSocket CreateFromStream(Stream stream, bool isServer, string subProtocol, TimeSpan keepAliveInterval) =>
            WebSocket.CreateFromStream(stream, isServer, subProtocol, keepAliveInterval);

        [Fact]
        public static void DefaultKeepAliveInterval_ValidValue()
        {
            Assert.True(WebSocket.DefaultKeepAliveInterval > TimeSpan.Zero);
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(0)]
        public static void CreateClientBuffer_InvalidSendValues(int size)
        {
            AssertExtensions.Throws<ArgumentOutOfRangeException>("sendBufferSize", () => WebSocket.CreateClientBuffer(256, size));
        }

        [Theory]
        [InlineData(16)]
        [InlineData(64 * 1024)]
        public static void CreateClientBuffer_ValidSendValues(int size)
        {
            ArraySegment<byte> buffer = WebSocket.CreateClientBuffer(256, size);
            Assert.InRange(buffer.Count, size, int.MaxValue);
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(0)]
        public static void CreateClientBuffer_InvalidReceiveValues(int size)
        {
            AssertExtensions.Throws<ArgumentOutOfRangeException>("receiveBufferSize", () => WebSocket.CreateClientBuffer(size, 16));
        }

        [Theory]
        [InlineData(256)]
        [InlineData(64 * 1024)]
        public static void CreateClientBuffer_ValidReceiveValues(int size)
        {
            ArraySegment<byte> buffer = WebSocket.CreateClientBuffer(size, 16);
            Assert.InRange(buffer.Count, size, int.MaxValue);
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(0)]
        public static void CreateServerBuffer_InvalidReceiveValues(int size)
        {
            AssertExtensions.Throws<ArgumentOutOfRangeException>("receiveBufferSize", () => WebSocket.CreateServerBuffer(size));
        }

        [Theory]
        [InlineData(256)]
        [InlineData(64 * 1024)]
        public static void CreateServerBuffer_ValidReceiveValues(int size)
        {
            ArraySegment<byte> buffer = WebSocket.CreateServerBuffer(size);
            Assert.InRange(buffer.Count, size, int.MaxValue);
        }

        [Fact]
        public static void CreateClientWebSocket_InvalidArguments_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => WebSocket.CreateClientWebSocket(
                null, "subProtocol", 16480, 9856, TimeSpan.FromSeconds(30), false, WebSocket.CreateClientBuffer(16480, 9856)));

            Assert.Throws<ArgumentException>(() => WebSocket.CreateClientWebSocket(
                new MemoryStream(), "    ", 16480, 9856, TimeSpan.FromSeconds(30), false, WebSocket.CreateClientBuffer(16480, 9856)));
            Assert.Throws<ArgumentException>(() => WebSocket.CreateClientWebSocket(
                new MemoryStream(), "\xFF", 16480, 9856, TimeSpan.FromSeconds(30), false, WebSocket.CreateClientBuffer(16480, 9856)));

            Assert.Throws<ArgumentOutOfRangeException>(() => WebSocket.CreateClientWebSocket(
                new MemoryStream(), "subProtocol", 0, 9856, TimeSpan.FromSeconds(30), false, WebSocket.CreateClientBuffer(16480, 9856)));
            Assert.Throws<ArgumentOutOfRangeException>(() => WebSocket.CreateClientWebSocket(
                new MemoryStream(), "subProtocol", 16480, 0, TimeSpan.FromSeconds(30), false, WebSocket.CreateClientBuffer(16480, 9856)));
            Assert.Throws<ArgumentOutOfRangeException>(() => WebSocket.CreateClientWebSocket(
                new MemoryStream(), "subProtocol", 16480, 9856, TimeSpan.FromSeconds(-2), false, WebSocket.CreateClientBuffer(16480, 9856)));
        }

        [Fact]
        public static void RegisterPrefixes_Unsupported()
        {
#pragma warning disable 0618 // Obsolete API
            Assert.Throws<PlatformNotSupportedException>(() => WebSocket.RegisterPrefixes());
#pragma warning restore 0618
        }

        [Fact]
        public static void IsApplicationTargeting45_AlwaysTrue()
        {
#pragma warning disable 0618 // Obsolete API
            Assert.True(WebSocket.IsApplicationTargeting45());
#pragma warning restore 0618
        }

        [Theory]
        [InlineData(WebSocketState.None)]
        [InlineData(WebSocketState.Connecting)]
        [InlineData(WebSocketState.Open)]
        [InlineData(WebSocketState.CloseSent)]
        [InlineData(WebSocketState.CloseReceived)]
        [InlineData((WebSocketState)(-1))]
        [InlineData((WebSocketState)(7))]
        public static void IsStateTerminal_NonTerminalReturnsFalse(WebSocketState state)
        {
            Assert.False(ExposeProtectedWebSocket.IsStateTerminal(state));
        }

        [Theory]
        [InlineData(WebSocketState.Closed)]
        [InlineData(WebSocketState.Aborted)]
        public static void IsStateTerminal_TerminalReturnsTrue(WebSocketState state)
        {
            Assert.True(ExposeProtectedWebSocket.IsStateTerminal(state));
        }

        [Theory]
        [InlineData(WebSocketState.Closed, new WebSocketState[] { })]
        [InlineData(WebSocketState.Closed, new WebSocketState[] { WebSocketState.Open })]
        [InlineData(WebSocketState.Open, new WebSocketState[] { WebSocketState.Aborted, WebSocketState.CloseSent })]
        public static void ThrowOnInvalidState_ThrowsIfNotInValidList(WebSocketState state, WebSocketState[] validStates)
        {
            WebSocketException wse = Assert.Throws<WebSocketException>(() => ExposeProtectedWebSocket.ThrowOnInvalidState(state, validStates));
            Assert.Equal(WebSocketError.InvalidState, wse.WebSocketErrorCode);
        }

        [Theory]
        [InlineData(WebSocketState.Open, new WebSocketState[] { WebSocketState.Open })]
        [InlineData(WebSocketState.Open, new WebSocketState[] { WebSocketState.Open, WebSocketState.Aborted, WebSocketState.Closed })]
        [InlineData(WebSocketState.Open, new WebSocketState[] { WebSocketState.Aborted, WebSocketState.Open, WebSocketState.Closed })]
        [InlineData(WebSocketState.Open, new WebSocketState[] { WebSocketState.Aborted, WebSocketState.CloseSent, WebSocketState.Open })]
        public static void ThrowOnInvalidState_SuccessIfInList(WebSocketState state, WebSocketState[] validStates)
        {
            ExposeProtectedWebSocket.ThrowOnInvalidState(state, validStates);
        }

        [Fact]
        public void ValueWebSocketReceiveResult_Ctor_InvalidArguments_Throws()
        {
            AssertExtensions.Throws<ArgumentOutOfRangeException>("count", () => new ValueWebSocketReceiveResult(-1, WebSocketMessageType.Text, true));
            AssertExtensions.Throws<ArgumentOutOfRangeException>("count", () => new ValueWebSocketReceiveResult(int.MinValue, WebSocketMessageType.Text, true));

            AssertExtensions.Throws<ArgumentOutOfRangeException>("messageType", () => new ValueWebSocketReceiveResult(0, (WebSocketMessageType)(-1), true));
            AssertExtensions.Throws<ArgumentOutOfRangeException>("messageType", () => new ValueWebSocketReceiveResult(0, (WebSocketMessageType)(3), true));
            AssertExtensions.Throws<ArgumentOutOfRangeException>("messageType", () => new ValueWebSocketReceiveResult(0, (WebSocketMessageType)(int.MinValue), true));
            AssertExtensions.Throws<ArgumentOutOfRangeException>("messageType", () => new ValueWebSocketReceiveResult(0, (WebSocketMessageType)(int.MaxValue), true));
        }

        [Theory]
        [InlineData(0, WebSocketMessageType.Text, true)]
        [InlineData(0, WebSocketMessageType.Text, false)]
        [InlineData(42, WebSocketMessageType.Binary, false)]
        [InlineData(int.MaxValue, WebSocketMessageType.Close, false)]
        [InlineData(int.MaxValue, WebSocketMessageType.Close, true)]
        public void ValueWebSocketReceiveResult_Ctor_ValidArguments_Roundtrip(int count, WebSocketMessageType messageType, bool endOfMessage)
        {
            ValueWebSocketReceiveResult r = new ValueWebSocketReceiveResult(count, messageType, endOfMessage);
            Assert.Equal(count, r.Count);
            Assert.Equal(messageType, r.MessageType);
            Assert.Equal(endOfMessage, r.EndOfMessage);
        }

        [Fact]
        public async Task ThrowWhenContinuationWithDifferentCompressionFlags()
        {
            using WebSocket client = CreateFromStream(new MemoryStream(), isServer: false, null, TimeSpan.Zero);

            await client.SendAsync(Memory<byte>.Empty, WebSocketMessageType.Text, WebSocketMessageFlags.DisableCompression, default);
            Assert.Throws<ArgumentException>("messageFlags", () =>
               client.SendAsync(Memory<byte>.Empty, WebSocketMessageType.Binary, WebSocketMessageFlags.EndOfMessage, default));
        }

        [Fact]
        public async Task SendAsync_FlushAsyncSyncFaulted_WrapsExceptionInWebSocketException()
        {
            var underlying = new IOException("flush failed");
            using var stream = new WebSocketTestStream { FlushException = underlying };
            using WebSocket ws = WebSocket.CreateFromStream(
                stream, isServer: false, subProtocol: null, keepAliveInterval: Timeout.InfiniteTimeSpan);

            var buffer = new ArraySegment<byte>(new byte[] { 1, 2, 3 });

            WebSocketException ex = await Assert.ThrowsAsync<WebSocketException>(
                () => ws.SendAsync(buffer, WebSocketMessageType.Binary, endOfMessage: true, CancellationToken.None));

            Assert.Equal(WebSocketError.ConnectionClosedPrematurely, ex.WebSocketErrorCode);
            Assert.Same(underlying, ex.InnerException);
        }

        [Fact]
        public async Task ReceiveAsync_ServerUnmaskedFrame_ThrowsWebSocketException()
        {
            byte[] frame = { 0x81, 0x05, 0x48, 0x65, 0x6C, 0x6C, 0x6F };
            using var stream = new MemoryStream();
            stream.Write(frame, 0, frame.Length);
            stream.Position = 0;
            using WebSocket websocket = WebSocket.CreateFromStream(stream, new WebSocketCreationOptions { IsServer = true });
            WebSocketException exception = await Assert.ThrowsAsync<WebSocketException>(() =>
                websocket.ReceiveAsync(new byte[5], CancellationToken.None));
            Assert.Equal(SR.net_Websockets_ServerReceivedUnmaskedFrame, exception.Message);
            Assert.Equal(WebSocketState.Aborted, websocket.State);
        }

        [Fact]
        public async Task ReceiveAsync_WhenDisposedInParallel_DoesNotGetStuck()
        {
            using var stream = new WebSocketTestStream();
            using var websocket = WebSocket.CreateFromStream(stream, new WebSocketCreationOptions());

            // Note: Calling ReceiveAsync() multiple times at once results in undefined behavior
            // per public API docs, but it is necessary to reliably verify that bug #97911 is fixed.
            Task r1 = websocket.ReceiveAsync(new Memory<byte>(new byte[1]), default).AsTask();
            Task r2 = websocket.ReceiveAsync(new Memory<byte>(new byte[1]), default).AsTask();
            Task r3 = websocket.ReceiveAsync(new Memory<byte>(new byte[1]), default).AsTask();

            websocket.Dispose();

            await Assert.ThrowsAsync<WebSocketException>(() => r1.WaitAsync(TestHelper.PassingTestTimeout));
            await Assert.ThrowsAsync<WebSocketException>(() => r2.WaitAsync(TestHelper.PassingTestTimeout));
            await Assert.ThrowsAsync<WebSocketException>(() => r3.WaitAsync(TestHelper.PassingTestTimeout));
        }

        [Fact]
        public async Task ReceiveAsync_AfterCancellationDoReceiveAsync_ThrowsWebSocketException()
        {
            using var stream = new WebSocketTestStream();
            using var websocket = WebSocket.CreateFromStream(stream, new WebSocketCreationOptions());
            var recvBuffer = new byte[100];
            var segment = new ArraySegment<byte>(recvBuffer);
            var cts = new CancellationTokenSource();

            Task receive = websocket.ReceiveAsync(segment, cts.Token);
            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => receive);

            WebSocketException ex = await Assert.ThrowsAsync<WebSocketException>(() =>
                websocket.ReceiveAsync(segment, CancellationToken.None));
            Assert.Equal(
                SR.Format(SR.net_WebSockets_InvalidState, "Aborted", "Open, CloseSent"),
                ex.Message);
        }

        [Fact]
        public async Task SendAsync_AlreadyCanceledToken_AbortsConnectionAndThrowsOperationCanceledException()
        {
            using var stream = new WebSocketTestStream();
            using var websocket = WebSocket.CreateFromStream(stream, new WebSocketCreationOptions());

            var cts = new CancellationTokenSource();
            cts.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                websocket.SendAsync(new byte[] { 1, 2, 3 }, WebSocketMessageType.Binary, endOfMessage: true, cts.Token));

            Assert.Equal(WebSocketState.Aborted, websocket.State);
        }

        public enum CanceledIOOperation
        {
            SendWrite,
            SendFlush,
            ReceiveRead,
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        [InlineData(CanceledIOOperation.SendWrite)]
        [InlineData(CanceledIOOperation.SendFlush)]
        [InlineData(CanceledIOOperation.ReceiveRead)]
        public async Task CanceledIOBeforeAbortCallback_AbortsConnection(CanceledIOOperation operation)
        {
            using var stream = new CanceledIOStream(operation);
            using var websocket = WebSocket.CreateFromStream(stream, new WebSocketCreationOptions());
            using var cts = new CancellationTokenSource();
            using var releaseCallback = new ManualResetEventSlim();

            Task pending = operation == CanceledIOOperation.ReceiveRead ?
                websocket.ReceiveAsync(new ArraySegment<byte>(new byte[1]), cts.Token) :
                websocket.SendAsync(new ArraySegment<byte>(new byte[] { 1 }), WebSocketMessageType.Binary, endOfMessage: true, cts.Token);
            Assert.False(pending.IsCompleted);

            // Keep the older WebSocket abort callback pending until the canceled operation completes.
            using CancellationTokenRegistration registration = cts.Token.Register(() =>
            {
                stream.CancelPendingOperation(cts.Token);
                Assert.True(releaseCallback.Wait(TestHelper.PassingTestTimeout));
            });

            Task cancel = Task.Run(() => cts.Cancel());
            try
            {
                OperationCanceledException exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(
                    () => pending.WaitAsync(TestHelper.PassingTestTimeout));
                Assert.Equal(cts.Token, exception.CancellationToken);
                Assert.Equal(WebSocketState.Aborted, websocket.State);
            }
            finally
            {
                releaseCallback.Set();
                await cancel.WaitAsync(TestHelper.PassingTestTimeout);
            }

            Assert.Equal(WebSocketState.Aborted, websocket.State);
        }

        private sealed class CanceledIOStream(CanceledIOOperation operation) : WebSocketTestStream
        {
            private readonly TaskCompletionSource<int> _pendingOperation = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public void CancelPendingOperation(CancellationToken cancellationToken) =>
                _pendingOperation.SetCanceled(cancellationToken);

            public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken) =>
                operation == CanceledIOOperation.ReceiveRead ? new ValueTask<int>(_pendingOperation.Task) : base.ReadAsync(buffer, cancellationToken);

            public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken) =>
                operation == CanceledIOOperation.SendWrite ? new ValueTask(_pendingOperation.Task) : base.WriteAsync(buffer, cancellationToken);

            public override Task FlushAsync(CancellationToken cancellationToken) =>
                operation == CanceledIOOperation.SendFlush ? _pendingOperation.Task : base.FlushAsync(cancellationToken);
        }

        [Fact]
        public async Task SendAsync_CancelWhileWaitingForSendMutex_AbortsConnectionAndThrowsOperationCanceledException()
        {
            using var stream = new GatedWriteStream();
            using var websocket = WebSocket.CreateFromStream(stream, new WebSocketCreationOptions());

            // Start a send with a non-cancelable token; it acquires the send mutex synchronously
            // and then blocks inside the (gated) write, simulating another in-flight send -- e.g. a
            // keep-alive ping -- holding the mutex.
            Task firstSend = websocket.SendAsync(new byte[] { 1 }, WebSocketMessageType.Binary, endOfMessage: true, CancellationToken.None);
            await stream.WriteStarted;

            // Issue a second, cancelable send. Since the mutex is held, it must wait to acquire it.
            using var cts = new CancellationTokenSource();
            Task secondSend = websocket.SendAsync(new byte[] { 2 }, WebSocketMessageType.Binary, endOfMessage: true, cts.Token);

            // Cancel while the second send is still waiting on the send mutex.
            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => secondSend);

            Assert.Equal(WebSocketState.Aborted, websocket.State);

            // Unblock the first send so it can finish (successfully or not -- that's not what this
            // test is about) and the test can complete deterministically.
            stream.ReleaseWrite();
            try
            {
                await firstSend;
            }
            catch
            {
            }
        }

        /// <summary>A test stream whose first WriteAsync blocks until released, allowing tests to
        /// deterministically create contention on the WebSocket's internal send mutex.</summary>
        private sealed class GatedWriteStream : WebSocketTestStream
        {
            private readonly TaskCompletionSource _writeStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
            private readonly TaskCompletionSource _releaseWrite = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public Task WriteStarted => _writeStarted.Task;

            public void ReleaseWrite() => _releaseWrite.TrySetResult();

            public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken)
            {
                _writeStarted.TrySetResult();
                await _releaseWrite.Task.ConfigureAwait(false);
                await base.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
            }
        }

        public abstract class ExposeProtectedWebSocket : WebSocket
        {
            public static new bool IsStateTerminal(WebSocketState state) =>
                WebSocket.IsStateTerminal(state);
            public static new void ThrowOnInvalidState(WebSocketState state, params WebSocketState[] validStates) =>
                WebSocket.ThrowOnInvalidState(state, validStates);
        }
    }
}
