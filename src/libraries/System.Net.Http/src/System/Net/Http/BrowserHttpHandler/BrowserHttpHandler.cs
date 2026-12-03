// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Security;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices.JavaScript;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics.CodeAnalysis;

namespace System.Net.Http
{
    // **Note** on `Task.ConfigureAwait(continueOnCapturedContext: true)` for the WebAssembly Browser.
    // the JavaScript objects have thread affinity, it is necessary that the continuations run the same thread as the start of the async method.
    internal sealed class BrowserHttpHandler : HttpMessageHandler
    {
        private bool _allowAutoRedirect = HttpHandlerDefaults.DefaultAutomaticRedirection;
        // flag to determine if the _allowAutoRedirect was explicitly set or not.
        private bool _isAllowAutoRedirectTouched;

        #region PlatformNotSupported
#pragma warning disable CA1822
        public bool UseCookies
        {
            get => throw new PlatformNotSupportedException();
            set => throw new PlatformNotSupportedException();
        }

        public CookieContainer CookieContainer
        {
            get => throw new PlatformNotSupportedException();
            set => throw new PlatformNotSupportedException();
        }

        public DecompressionMethods AutomaticDecompression
        {
            get => throw new PlatformNotSupportedException();
            set => throw new PlatformNotSupportedException();
        }

        public bool UseProxy
        {
            get => throw new PlatformNotSupportedException();
            set => throw new PlatformNotSupportedException();
        }

        public IWebProxy? Proxy
        {
            get => throw new PlatformNotSupportedException();
            set => throw new PlatformNotSupportedException();
        }

        public ICredentials? DefaultProxyCredentials
        {
            get => throw new PlatformNotSupportedException();
            set => throw new PlatformNotSupportedException();
        }

        public bool PreAuthenticate
        {
            get => throw new PlatformNotSupportedException();
            set => throw new PlatformNotSupportedException();
        }

        public ICredentials? Credentials
        {
            get => throw new PlatformNotSupportedException();
            set => throw new PlatformNotSupportedException();
        }

        public int MaxAutomaticRedirections
        {
            get => throw new PlatformNotSupportedException();
            set => throw new PlatformNotSupportedException();
        }

        public int MaxConnectionsPerServer
        {
            get => throw new PlatformNotSupportedException();
            set => throw new PlatformNotSupportedException();
        }

        public int MaxResponseHeadersLength
        {
            get => throw new PlatformNotSupportedException();
            set => throw new PlatformNotSupportedException();
        }

        public SslClientAuthenticationOptions SslOptions
        {
            get => throw new PlatformNotSupportedException();
            set => throw new PlatformNotSupportedException();
        }
#pragma warning restore CA1822
        #endregion

        public bool AllowAutoRedirect
        {
            get => _allowAutoRedirect;
            set
            {
                _allowAutoRedirect = value;
                _isAllowAutoRedirectTouched = true;
            }
        }

        internal ClientCertificateOption ClientCertificateOptions;

        public const bool SupportsAutomaticDecompression = false;
        public const bool SupportsProxy = false;
        public const bool SupportsRedirectConfiguration = true;

        public IDictionary<string, object?> Properties => field ??= new Dictionary<string, object?>();

        protected internal override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (!RuntimeFeature.IsMultithreadingSupported)
            {
                throw new PlatformNotSupportedException();
            }
            return BrowserHttpController.RunSynchronously(() => SendAsync(request, cancellationToken));
        }

        protected internal override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            bool? allowAutoRedirect = _isAllowAutoRedirectTouched ? AllowAutoRedirect : null;
            var controller = new BrowserHttpController(request, allowAutoRedirect, cancellationToken);
            return controller.CallFetch();
        }
    }

    internal sealed class BrowserHttpController : IDisposable
    {
        private static readonly HttpRequestOptionsKey<bool> EnableStreamingRequest = new HttpRequestOptionsKey<bool>("WebAssemblyEnableStreamingRequest");
        private static readonly HttpRequestOptionsKey<bool> EnableStreamingResponse = new HttpRequestOptionsKey<bool>("WebAssemblyEnableStreamingResponse");
        private static readonly HttpRequestOptionsKey<IDictionary<string, object>> FetchOptions = new HttpRequestOptionsKey<IDictionary<string, object>>("WebAssemblyFetchOptions");

        [FeatureSwitchDefinition("System.Net.Http.WasmEnableStreamingResponse")]
        internal static bool FeatureEnableStreamingResponse { get; } = AppContextConfigHelper.GetBooleanConfig("System.Net.Http.WasmEnableStreamingResponse", "DOTNET_WASM_ENABLE_STREAMING_RESPONSE", defaultValue: true);

        internal readonly JSObject _jsController;
        private readonly CancellationTokenRegistration _abortRegistration;
        private readonly string[] _optionNames;
        private readonly object?[] _optionValues;
        private readonly string[] _headerNames;
        private readonly string[] _headerValues;
        private readonly string uri;
        private readonly CancellationToken _cancellationToken;
        private readonly HttpRequestMessage _request;
        internal bool _isDisposed;

        public BrowserHttpController(HttpRequestMessage request, bool? allowAutoRedirect, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(request.RequestUri);

            _cancellationToken = cancellationToken;
            _request = request;

            JSObject httpController = BrowserHttpInterop.CreateController();
            CancellationTokenRegistration abortRegistration = cancellationToken.Register(static s =>
            {
                JSObject _httpController = (JSObject)s!;

                if (!_httpController.IsDisposed)
                {
                    BrowserHttpInterop.Abort(_httpController);
                }
            }, httpController);


            _jsController = httpController;
            _abortRegistration = abortRegistration;

            uri = request.RequestUri.IsAbsoluteUri ? request.RequestUri.AbsoluteUri : request.RequestUri.ToString();

            bool hasFetchOptions = request.Options.TryGetValue(FetchOptions, out IDictionary<string, object>? fetchOptions);
            int optionCount = 1 + (allowAutoRedirect.HasValue ? 1 : 0) + (hasFetchOptions && fetchOptions != null ? fetchOptions.Count : 0);
            int optionIndex = 0;

            // note there could be more values for each header name and so this is just name count
            int headerCount = request.Headers.Count + (request.Content?.Headers.Count ?? 0);

            _optionNames = new string[optionCount];
            _optionValues = new object?[optionCount];

            _optionNames[optionIndex] = "method";
            _optionValues[optionIndex] = request.Method.Method;
            optionIndex++;
            if (allowAutoRedirect.HasValue)
            {
                _optionNames[optionIndex] = "redirect";
                _optionValues[optionIndex] = allowAutoRedirect.Value ? "follow" : "manual";
                optionIndex++;
            }

            if (hasFetchOptions && fetchOptions != null)
            {
                foreach (KeyValuePair<string, object> item in fetchOptions)
                {
                    _optionNames[optionIndex] = item.Key;
                    _optionValues[optionIndex] = item.Value;
                    optionIndex++;
                }
            }

            var headerNames = new List<string>(headerCount);
            var headerValues = new List<string>(headerCount);

            foreach (KeyValuePair<string, IEnumerable<string>> header in request.Headers)
            {
                foreach (string value in header.Value)
                {
                    headerNames.Add(header.Key);
                    headerValues.Add(value);
                }
            }

            if (request.Content != null)
            {
                foreach (KeyValuePair<string, IEnumerable<string>> header in request.Content.Headers)
                {
                    foreach (string value in header.Value)
                    {
                        headerNames.Add(header.Key);
                        headerValues.Add(value);
                    }
                }
            }
            _headerNames = headerNames.ToArray();
            _headerValues = headerValues.ToArray();
        }

        // The blocking variants of the async operations, for HttpClient.Send and the sync stream APIs with threads.
        // The operation runs on the thread pool, so that none of its continuations needs the blocked thread. Its JS calls
        // run in the networking realm or in the realm of the calling JSWebWorker, not on the UI thread.
        // A blocking wait on the main thread or a JSWebWorker thread is subject to JSThreadBlockingMode.
        internal static T RunSynchronously<T>(Func<Task<T>> operation)
        {
            Debug.Assert(RuntimeFeature.IsMultithreadingSupported);
            return Task.Run(operation).GetAwaiter().GetResult();
        }

        internal static void RunSynchronously(Func<Task> operation)
        {
            Debug.Assert(RuntimeFeature.IsMultithreadingSupported);
            Task.Run(operation).GetAwaiter().GetResult();
        }

        public async Task<HttpResponseMessage> CallFetch()
        {
            CancellationHelper.ThrowIfCancellationRequested(_cancellationToken);

            BrowserHttpWriteStream? writeStream = null;
            Task fetchPromise;
            bool streamingRequestEnabled = false;

            try
            {
                if (_request.Content != null)
                {
                    if (BrowserHttpInterop.SupportsStreamingRequest())
                    {
                        _request.Options.TryGetValue(EnableStreamingRequest, out streamingRequestEnabled);
                    }

                    if (streamingRequestEnabled)
                    {
                        fetchPromise = BrowserHttpInterop.FetchStream(_jsController, uri, _headerNames, _headerValues, _optionNames, _optionValues);
                        writeStream = new BrowserHttpWriteStream(this);
                        try
                        {
                            await _request.Content.CopyToAsync(writeStream, _cancellationToken).ConfigureAwait(false);
                            var closePromise = BrowserHttpInterop.TransformStreamClose(_jsController);
                            await BrowserHttpInterop.CancellationHelper(closePromise, _cancellationToken, _jsController).ConfigureAwait(false);
                        }
                        catch (JSException jse) when (jse.Message.Contains("BrowserHttpWriteStream.Rejected", StringComparison.Ordinal))
                        {
                            // any error from pushing bytes will also appear in the fetch promise result
                        }
                    }
                    else
                    {
                        byte[] buffer = await _request.Content.ReadAsByteArrayAsync(_cancellationToken).ConfigureAwait(false);
                        CancellationHelper.ThrowIfCancellationRequested(_cancellationToken);

                        Memory<byte> bufferMemory = buffer.AsMemory();
                        // http_wasm_fetch_byte makes a copy of the bytes synchronously, so we can un-pin it synchronously
                        using MemoryHandle pinBuffer = bufferMemory.Pin();
#pragma warning disable CA2025
                        fetchPromise = BrowserHttpInterop.FetchBytes(_jsController, uri, _headerNames, _headerValues, _optionNames, _optionValues, pinBuffer, buffer.Length);
#pragma warning restore
                    }
                }
                else
                {
                    fetchPromise = BrowserHttpInterop.Fetch(_jsController, uri, _headerNames, _headerValues, _optionNames, _optionValues);
                }
                await BrowserHttpInterop.CancellationHelper(fetchPromise, _cancellationToken, _jsController).ConfigureAwait(false);

                return ConvertResponse();
            }
            catch (Exception ex)
            {
                Dispose(); // will also abort request
                if (ex is JSException jse)
                {
                    throw new HttpRequestException(jse.Message, jse);
                }
                throw;
            }
            finally
            {
                writeStream?.Dispose();
            }
        }

        private HttpResponseMessage ConvertResponse()
        {
            lock (this)
            {
                ThrowIfDisposed();
                string? responseType = BrowserHttpInterop.GetResponseType(_jsController);
                int status = BrowserHttpInterop.GetResponseStatus(_jsController);
                HttpResponseMessage responseMessage = new HttpResponseMessage((HttpStatusCode)status);
                responseMessage.RequestMessage = _request;
                if (responseType == "opaqueredirect")
                {
                    // Here we will set the ReasonPhrase so that it can be evaluated later.
                    // We do not have a status code but this will signal some type of what happened
                    // after interrogating the status code for success or not i.e. IsSuccessStatusCode
                    //
                    // https://developer.mozilla.org/en-US/docs/Web/API/Response/type
                    // opaqueredirect: The fetch request was made with redirect: "manual".
                    // The Response's status is 0, headers are empty, body is null and trailer is empty.
                    responseMessage.SetReasonPhraseWithoutValidation(responseType);
                }

                bool streamingResponseEnabled = FeatureEnableStreamingResponse;
                if (_request.Options.TryGetValue(EnableStreamingResponse, out var reqStreamingResponseEnabled))
                {
                    streamingResponseEnabled = reqStreamingResponseEnabled;
                }
                if (streamingResponseEnabled && !BrowserHttpInterop.SupportsStreamingResponse())
                {
                    throw new PlatformNotSupportedException("Streaming response is not supported in this browser.");
                }

                responseMessage.Content = streamingResponseEnabled
                    ? new StreamContent(new BrowserHttpReadStream(this))
                    : new BrowserHttpContent(this);

                BrowserHttpInterop.GetResponseHeaders(_jsController!, responseMessage.Headers, responseMessage.Content.Headers);

                return responseMessage;
            } //lock
        }

        public void ThrowIfDisposed()
        {
            lock (this)
            {
                ObjectDisposedException.ThrowIf(_isDisposed, this);
            } //lock
        }

        public void Dispose()
        {
            lock (this)
            {
                if (_isDisposed)
                    return;
                _isDisposed = true;
            }
            _abortRegistration.Dispose();
            if (_jsController != null)
            {
                if (!_jsController.IsDisposed)
                {
                    BrowserHttpInterop.Abort(_jsController);// aborts also response
                }
                _jsController.Dispose();
            }
        }
    }

    internal sealed class BrowserHttpWriteStream : Stream
    {
        private readonly BrowserHttpController _controller; // we don't own it, we don't dispose it from here

        public BrowserHttpWriteStream(BrowserHttpController controller)
        {
            ArgumentNullException.ThrowIfNull(controller);
            _controller = controller;
        }

        private Task WriteAsyncCore(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken)
        {
            CancellationHelper.ThrowIfCancellationRequested(cancellationToken);
            _controller.ThrowIfDisposed();

            // http_wasm_transform_stream_write makes a copy of the bytes synchronously, so we can dispose the handle synchronously
            using MemoryHandle pinBuffer = buffer.Pin();
#pragma warning disable CA2025
            Task writePromise = BrowserHttpInterop.TransformStreamWriteUnsafe(_controller._jsController, buffer, pinBuffer);
            return BrowserHttpInterop.CancellationHelper(writePromise, cancellationToken, _controller._jsController);
#pragma warning restore
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken)
        {
            return new ValueTask(WriteAsyncCore(buffer, cancellationToken));
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            ValidateBufferArguments(buffer, offset, count);
            return WriteAsyncCore(new ReadOnlyMemory<byte>(buffer, offset, count), cancellationToken);
        }

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => !_controller._isDisposed;

        protected override void Dispose(bool disposing)
        {
        }

        public override void Flush()
        {
        }

        #region PlatformNotSupported

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }
        public override long Length => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException();
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        #endregion

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (!RuntimeFeature.IsMultithreadingSupported)
            {
                throw new NotSupportedException(SR.net_http_synchronous_writes_not_supported);
            }
            ValidateBufferArguments(buffer, offset, count);
            BrowserHttpController.RunSynchronously(() => WriteAsync(buffer, offset, count, CancellationToken.None));
        }
    }

    internal sealed class BrowserHttpContent : HttpContent
    {
        private byte[]? _data;
        private int _length = -1;
        private readonly BrowserHttpController _controller;

        public BrowserHttpContent(BrowserHttpController controller)
        {
            ArgumentNullException.ThrowIfNull(controller);
            _controller = controller;
        }

        // TODO allocate smaller buffer and call multiple times
        private async ValueTask<byte[]> GetResponseData(CancellationToken cancellationToken)
        {
            Task<int> promise;
            lock (_controller)
            {
                if (_data != null)
                {
                    return _data;
                }
                _controller.ThrowIfDisposed();
                // nothing to orphan if we never create the promise
                CancellationHelper.ThrowIfCancellationRequested(cancellationToken);
                promise = BrowserHttpInterop.GetResponseLength(_controller._jsController!);
            } //lock
            _length = await BrowserHttpInterop.CancellationHelper(promise, cancellationToken, _controller._jsController).ConfigureAwait(false);
            lock (_controller)
            {
                _data = new byte[_length];

                BrowserHttpInterop.GetResponseBytes(_controller._jsController!, new Span<byte>(_data));

                return _data;
            } //lock
        }

        protected override async Task<Stream> CreateContentReadStreamAsync()
        {
            byte[] data = await GetResponseData(CancellationToken.None).ConfigureAwait(false);
            return new MemoryStream(data, writable: false);
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            SerializeToStreamAsync(stream, context, CancellationToken.None);

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(stream);

            byte[] data = await GetResponseData(cancellationToken).ConfigureAwait(false);
            await stream.WriteAsync(data, cancellationToken).ConfigureAwait(false);
        }

        protected override void SerializeToStream(Stream stream, TransportContext? context, CancellationToken cancellationToken)
        {
            if (!RuntimeFeature.IsMultithreadingSupported)
            {
                base.SerializeToStream(stream, context, cancellationToken);
                return;
            }
            ArgumentNullException.ThrowIfNull(stream);

            byte[] data = BrowserHttpController.RunSynchronously(() => GetResponseData(cancellationToken).AsTask());
            stream.Write(data);
        }

        protected internal override bool TryComputeLength(out long length)
        {
            if (_length != -1)
            {
                length = _length;
                return true;
            }

            length = 0;
            return false;
        }

        protected override void Dispose(bool disposing)
        {
            _controller.Dispose();
            base.Dispose(disposing);
        }
    }

    internal sealed class BrowserHttpReadStream : Stream
    {
        private readonly BrowserHttpController _controller; // we own the object and have to dispose it

        public BrowserHttpReadStream(BrowserHttpController controller)
        {
            _controller = controller;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (!RuntimeFeature.IsMultithreadingSupported)
            {
                throw new NotSupportedException(SR.net_http_synchronous_reads_not_supported);
            }
            ValidateBufferArguments(buffer, offset, count);
            return BrowserHttpController.RunSynchronously(() => ReadAsync(buffer, offset, count, CancellationToken.None));
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
        {
            _controller.ThrowIfDisposed();
            // bail out before pinning, so the buffer can't be unpinned while JS still writes to it
            CancellationHelper.ThrowIfCancellationRequested(cancellationToken);

            MemoryHandle pinBuffer = buffer.Pin();
            int bytesCount;
            try
            {
                _controller.ThrowIfDisposed();

                var promise = BrowserHttpInterop.GetStreamedResponseBytesUnsafe(_controller._jsController, buffer, pinBuffer);
                bytesCount = await BrowserHttpInterop.CancellationHelper(promise, cancellationToken, _controller._jsController).ConfigureAwait(false);
            }
            finally
            {
                // this must be after await, because http_wasm_get_streamed_response_bytes is using the buffer in a continuation
                pinBuffer.Dispose();
            }
            return bytesCount;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            ValidateBufferArguments(buffer, offset, count);
            return ReadAsync(new Memory<byte>(buffer, offset, count), cancellationToken).AsTask();
        }

        public override bool CanRead => !_controller._isDisposed;
        public override bool CanSeek => false;
        public override bool CanWrite => false;

        protected override void Dispose(bool disposing)
        {
            _controller.Dispose();
        }

        public override void Flush()
        {
        }

        #region PlatformNotSupported

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }
        public override long Length => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException();
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }
        #endregion
    }

    internal static class AppContextConfigHelper
    {
        internal static bool GetBooleanConfig(string switchName, string envVariable, bool defaultValue = false)
        {
            string? str = Environment.GetEnvironmentVariable(envVariable);
            if (str != null)
            {
                if (str == "1" || str.Equals("true", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
                if (str == "0" || str.Equals("false", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }
            return AppContext.TryGetSwitch(switchName, out bool value) ? value : defaultValue;
        }
    }
}
