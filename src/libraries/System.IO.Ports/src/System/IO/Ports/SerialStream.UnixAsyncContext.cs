// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics;
using System.IO.Ports;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
using Signals = Interop.Termios.Signals;

namespace System.IO.Ports
{
    internal sealed partial class SerialStream
    {
        private enum ReceiveThresholdResult
        {
            Success,
            Eof,
            Error,
            Disposed,
        }

        // Caches up to SerialPort.ReceivedBytesThreshold.
        private byte[]? _thresholdBuffer;
        private int _thresholdBufferCount;
        // Guards guards the _thresholdBuffer which different concurrent readers may try to use.
        private readonly object ReadLock = new();

        // Enables waiting for all previous writes to have completed.
        private int _pendingWrites;
        private readonly object _pendingWritesLock = new();

        // Track how many bytes were available when we raised DataReceived.
        // We use this to track how many bytes were read and start watching for new data when the user consumed enough.
        private volatile int _cachedBytesAvailable;
        private int _waitingForReceiveThreshold;

        internal int Read(byte[] array, int offset, int count, int timeout)
        {
            CheckReadWriteArguments(array, offset, count);

            if (count == 0)
                return 0;

            using CancellationTokenSource? cts = GetCancellationTokenSourceFromTimeout(timeout);
            Task<int> t = ReadAsync(array, offset, count, cts?.Token ?? CancellationToken.None);
            try
            {
                return t.GetAwaiter().GetResult();
            }
            catch (OperationCanceledException) when (cts is { IsCancellationRequested: true })
            {
                throw new TimeoutException();
            }
        }

        public override Task<int> ReadAsync(byte[] array, int offset, int count, CancellationToken cancellationToken)
        {
            CheckReadWriteArguments(array, offset, count);

            if (count == 0)
                return Task<int>.FromResult(0);

            return ReadAsync(new Memory<byte>(array, offset, count), cancellationToken).AsTask();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            SafeFileHandle handle = CheckHandle();

            if (buffer.IsEmpty)
                return 0;

            while (true)
            {
                int read;
                ValueTask<int> wait = default;
                lock (ReadLock)
                {
                    read = DrainAndRead(handle, buffer.Span);
                    if (read < 0)
                    {
                        wait = RandomAccess.ReadAsync(handle, Memory<byte>.Empty, fileOffset: 0, cancellationToken);
                    }
                }

                if (read >= 0)
                {
                    if (read > 0)
                    {
                        OnBytesRead(read);
                    }
                    return read;
                }

                await wait.ConfigureAwait(false);
            }

            unsafe int DrainAndRead(SafeFileHandle handle, Span<byte> destination)
            {
                Debug.Assert(Monitor.IsEntered(ReadLock));

                // Consume bytes previously drained into the threshold buffer.
                int length = _thresholdBufferCount;
                if (length > 0)
                {
                    length = Math.Min(length, destination.Length);
                    _thresholdBuffer.AsSpan(0, length).CopyTo(destination);

                    int remaining = _thresholdBufferCount - length;
                    if (remaining > 0)
                    {
                        Buffer.BlockCopy(_thresholdBuffer!, length, _thresholdBuffer!, 0, remaining);
                    }
                    _thresholdBufferCount = remaining;

                    if (length == destination.Length)
                    {
                        return length;
                    }
                }

                // Read the handle.
                destination = destination.Slice(length);
                fixed (byte* bufPtr = &MemoryMarshal.GetReference(destination))
                {
                    int read = Interop.Serial.Read(handle, bufPtr, destination.Length);
                    if (read > 0)
                    {
                        return length + read;
                    }
                    if (read == 0)
                    {
                        return length;
                    }

                    Interop.ErrorInfo errorInfo = Interop.Sys.GetLastErrorInfo();
                    if (IsPending(errorInfo))
                    {
                        return length > 0 ? length : -1;
                    }
                    throw Interop.GetIOException(errorInfo);
                }
            }
        }

        public override Task WriteAsync(byte[] array, int offset, int count, CancellationToken cancellationToken)
        {
            CheckWriteArguments(array, offset, count);

            if (count == 0)
                return Task.CompletedTask;

            return WriteAsync(new ReadOnlyMemory<byte>(array, offset, count), cancellationToken).AsTask();
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            CheckWriteArguments();

            if (buffer.IsEmpty)
                return ValueTask.CompletedTask;

            return WriteAsync(buffer, SerialPort.InfiniteTimeout, cancellationToken);
        }

        internal void Write(byte[] array, int offset, int count, int timeout)
        {
            CheckWriteArguments(array, offset, count);

            if (count == 0)
                return;

            WriteAsync(new ReadOnlyMemory<byte>(array, offset, count), timeout, CancellationToken.None)
                .AsTask().GetAwaiter().GetResult();
        }

        private async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, int timeout, CancellationToken cancellationToken)
        {
            SafeFileHandle handle = CheckHandle();

            using CancellationTokenSource? cts = GetCancellationTokenSourceFromTimeout(timeout);
            CancellationToken ct = cts?.Token ?? cancellationToken;
            // Either a write timeout (from the sync Write, which passes no user token)
            // or a user token (from WriteAsync, which passes no timeout) — never both.
            Debug.Assert(cts is null || cancellationToken == CancellationToken.None);

            lock (_pendingWritesLock)
            {
                _pendingWrites++;
            }

            try
            {
                // The operation completes once the whole buffer has been written.
                await RandomAccess.WriteAsync(handle, buffer, fileOffset: 0, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cts is { IsCancellationRequested: true })
            {
                throw new TimeoutException();
            }
            finally
            {
                lock (_pendingWritesLock)
                {
                    _pendingWrites--;
                    if (_pendingWrites == 0)
                    {
                        Monitor.PulseAll(_pendingWritesLock);
                    }
                }
            }
        }

        private void DataReceiveEnable()
            => EnsureWaitForReceiveThreshold();

        private void FlushWrites()
        {
            CheckHandle();

            // Wait until all writes that were issued before the flush have completed.
            lock (_pendingWritesLock)
            {
                while (_pendingWrites > 0)
                {
                    Monitor.Wait(_pendingWritesLock);
                }
            }
        }

#pragma warning disable CA1822
        private void OnCtor() { }
        private void FinishPendingIORequests() { }
#pragma warning restore CA1822

        internal void DiscardInBuffer()
        {
            SafeFileHandle handle = CheckHandle();

            lock (ReadLock)
            {
                // This may or may not work depending on hardware.
                Interop.Termios.TermiosDiscard(handle, Interop.Termios.Queue.ReceiveQueue);

                _thresholdBufferCount = 0;
            }

            // Arming readable by reading (via OnBytesRead) might not happen due to clearing the readable data.
            // Ensure we're armed.
            if (_dataReceived != null)
            {
                EnsureWaitForReceiveThreshold();
            }
        }

        private async Task WaitForReceiveThresholdAsync()
        {
            while (true)
            {
                SafeFileHandle? handle = _handle;
                if (handle == null || _disposed)
                {
                    break;
                }

                int threshold = ReceivedBytesThreshold;
                int bytesAvailable;
                ReceiveThresholdResult result;
                bool met;

                ValueTask<int> wait = default;
                try
                {
                    lock (ReadLock)
                    {
                        bytesAvailable = Math.Max(Interop.Termios.TermiosGetAvailableBytes(handle, true), 0) + _thresholdBufferCount;
                        if (bytesAvailable >= threshold)
                        {
                            result = ReceiveThresholdResult.Success;
                            met = true;
                        }
                        else
                        {
                            met = ReadIntoThresholdBuffer(handle, threshold, out bytesAvailable, out result);
                        }

                        if (!met)
                        {
                            wait = RandomAccess.ReadAsync(handle, Memory<byte>.Empty, fileOffset: 0, CancellationToken.None);
                        }
                    }

                    if (met)
                    {
                        // Emit Eof for errors too so that the user gets "an" event to trigger a read.
                        Debug.Assert(result is ReceiveThresholdResult.Success or ReceiveThresholdResult.Eof or ReceiveThresholdResult.Error);
                        OnReceiveThreshold(bytesAvailable, result);
                        return;
                    }

                    await wait.ConfigureAwait(false);
                }
                catch (Exception e) when (e is ObjectDisposedException or OperationCanceledException)
                {
                    // The stream was disposed or the wait was aborted; no event should be raised.
                    OnReceiveThreshold(0, ReceiveThresholdResult.Disposed);
                    return;
                }
                catch (Exception e)
                {
                    // A device-level error (e.g. EIO on device removal) or an unexpected failure:
                    // raise Eof so the user gets an event and observes the error on their next read,
                    // like ReadIntoThresholdBuffer does.
                    if (e is not IOException)
                    {
                        Debug.Fail($"Unexpected exception in {nameof(WaitForReceiveThresholdAsync)}: {e}");
                    }
                    OnReceiveThreshold(0, ReceiveThresholdResult.Error);
                    return;
                }
            }

            Volatile.Write(ref _waitingForReceiveThreshold, 0);

            unsafe bool ReadIntoThresholdBuffer(SafeFileHandle handle, int threshold, out int bytesAvailable, out ReceiveThresholdResult result)
            {
                Debug.Assert(Monitor.IsEntered(ReadLock));

                int currentCount = _thresholdBufferCount;

                if (_thresholdBuffer == null || _thresholdBuffer.Length < threshold)
                {
                    Array.Resize(ref _thresholdBuffer, threshold);
                }

                fixed (byte* bufPtr = &_thresholdBuffer[currentCount])
                {
                    int bytesRead = Interop.Serial.Read(handle, bufPtr, threshold - currentCount);
                    bytesAvailable = _thresholdBufferCount = currentCount + Math.Max(bytesRead, 0);
                    if (bytesRead < 0 && !IsPending(Interop.Sys.GetLastErrorInfo()))
                    {
                        result = ReceiveThresholdResult.Error;
                        return true;
                    }
                    bool eof = bytesRead == 0;
                    result = eof ? ReceiveThresholdResult.Eof : ReceiveThresholdResult.Success;
                    return eof || bytesAvailable >= threshold;
                }
            }
        }

        private void OnBytesRead(int bytesRead)
        {
            // Start watching for new data received event when the user consumed the previous data.
            Debug.Assert(bytesRead > 0);

            int remaining = Interlocked.Add(ref _cachedBytesAvailable, -bytesRead);
            // Clamp to zero: direct reads (without a prior OnReceiveThreshold) can make this negative.
            if (remaining < 0)
            {
                _cachedBytesAvailable = 0;
            }

            if (remaining < ReceivedBytesThreshold && _dataReceived != null)
            {
                EnsureWaitForReceiveThreshold();
            }
        }

        private void EnsureWaitForReceiveThreshold()
        {
            SafeFileHandle? handle = _handle;
            if (handle != null && Interlocked.CompareExchange(ref _waitingForReceiveThreshold, 1, 0) == 0)
            {
                _ = WaitForReceiveThresholdAsync();
            }
        }

        private void OnReceiveThreshold(int bytesAvailable, ReceiveThresholdResult result)
        {
            Volatile.Write(ref _waitingForReceiveThreshold, 0);

            if (_dataReceived == null)
            {
                return;
            }

            _cachedBytesAvailable = bytesAvailable;

            if (result == ReceiveThresholdResult.Success)
            {
                RaiseDataReceivedChars();
            }
            // Emit Eof for errors too so that the user gets "an" event to trigger a read.
            else if (result is ReceiveThresholdResult.Eof or ReceiveThresholdResult.Error)
            {
                RaiseDataReceivedEof();
            }
            else if (result == ReceiveThresholdResult.Disposed)
            { }
            else
            {
                OnRaiseCharsEventSkipped();
            }
        }

        internal void OnRaiseCharsEventSkipped()
        {
            // Unlikely: we didn't meet the threshold because it changed.
            EnsureWaitForReceiveThreshold();
        }

        // This is the same loop as UnixPollLoop implementation, but limited to the pin polling.
        private void IOLoop()
        {
            // EnsureIOLoopRunning asserts the handle is non-null before starting the loop,
            // and Dispose waits for the loop to finish before clearing the handle.
            Debug.Assert(_handle != null);
            Signals lastSignals = Interop.Termios.TermiosGetAllSignals(_handle);
            bool lastIsIdle = false;
            int ticksWhenIdleStarted = 0;

            while (IsOpen && !_disposed)
            {
                bool isIdle = _pinChanged == null;

                if (isIdle)
                {
                    if (!lastIsIdle)
                    {
                        ticksWhenIdleStarted = Environment.TickCount;
                    }
                    else if (Environment.TickCount - ticksWhenIdleStarted > IOLoopIdleTimeout)
                    {
                        lock (_ioLoopLock)
                        {
                            if (_pinChanged == null)
                            {
                                _ioLoop = null;
                                break;
                            }
                            else
                            {
                                lastIsIdle = false;
                                continue;
                            }
                        }
                    }
                }

                Thread.Sleep(1);

                if (_pinChanged != null)
                {
                    // Checking for changes could technically speaking be done by waiting with ioctl+TIOCMIWAIT
                    // This would require spinning new thread and also would potentially trigger events when
                    // user didn't have time to respond.
                    // Diffing seems to be a better option.
                    Signals current = Interop.Termios.TermiosGetAllSignals(_handle);

                    // There is no really good action we can take when this errors so just ignore
                    // a sinle event.
                    if (current != Signals.Error && lastSignals != Signals.Error)
                    {
                        Signals changed = current ^ lastSignals;
                        if (changed != Signals.None)
                        {
                            NotifyPinChanges(changed);
                        }
                    }

                    lastSignals = current;
                }

                lastIsIdle = isIdle;
            }
        }

        private static bool IsPending(Interop.ErrorInfo errorInfo)
            => errorInfo.Error is Interop.Error.EAGAIN or Interop.Error.EWOULDBLOCK;

        private static CancellationTokenSource? GetCancellationTokenSourceFromTimeout(int timeoutMs)
        {
            return timeoutMs == SerialPort.InfiniteTimeout ?
                null :
                new CancellationTokenSource(Math.Max(timeoutMs, TimeoutResolution));
        }

        private int GetBytesToReadCore(SafeFileHandle handle)
        {
            lock (ReadLock)
            {
                return Math.Max(Interop.Termios.TermiosGetAvailableBytes(handle, true), 0) + _thresholdBufferCount;
            }
        }
    }
}
