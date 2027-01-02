// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace System.Diagnostics
{
    public partial class Process
    {
        /// <summary>
        /// Reads from both standard output and standard error pipes as lines of text using Windows
        /// overlapped IO with wait handles for single-threaded synchronous multiplexing.
        /// Buffers are rented from the pool and returned when enumeration completes.
        /// </summary>
        private IEnumerable<ProcessOutputLine> ReadPipesToLines(
            int timeoutMs,
            Encoding outputEncoding,
            Encoding errorEncoding)
        {
            SafeFileHandle outputHandle = GetSafeHandleFromStreamReader(_standardOutput!);
            SafeFileHandle errorHandle = GetSafeHandleFromStreamReader(_standardError!);

            byte[] outputByteBuffer = ArrayPool<byte>.Shared.Rent(InitialReadAllBufferSize);
            byte[] errorByteBuffer = ArrayPool<byte>.Shared.Rent(InitialReadAllBufferSize);
            char[] outputCharBuffer = ArrayPool<char>.Shared.Rent(InitialReadAllBufferSize);
            char[] errorCharBuffer = ArrayPool<char>.Shared.Rent(InitialReadAllBufferSize);
            PinnedGCHandle<byte[]> outputPin = default, errorPin = default;
            // NativeOverlapped* can't be used as iterator state machine fields (pointers aren't
            // allowed in managed types). Store as nint and cast back inside scoped unsafe blocks.
            nint outputOverlappedNint = 0, errorOverlappedNint = 0;
            EventWaitHandle? outputEvent = null, errorEvent = null;
            bool outputDone = true, errorDone = true;
            // Tracks whether a ReadFile is actually outstanding on each overlapped, independent of
            // outputDone/errorDone (which track end-of-stream). A stream can be "not done" while
            // nothing is pending, e.g. if QueueRead throws right after the overlapped was reset.
            // CancelPendingIOIfNeeded in the finally block must only act when this is true.
            bool outputPending = false, errorPending = false;
            bool outputRefAdded = false, errorRefAdded = false;

            try
            {
                // The handles are used across yields, so they must stay open even if the Process is disposed in the meantime.
                outputHandle.DangerousAddRef(ref outputRefAdded);
                errorHandle.DangerousAddRef(ref errorRefAdded);

                // SAFETY: To be audited
                unsafe
                {
                    outputPin = new PinnedGCHandle<byte[]>(outputByteBuffer);
                    errorPin = new PinnedGCHandle<byte[]>(errorByteBuffer);
                }

                outputEvent = new EventWaitHandle(initialState: false, EventResetMode.ManualReset);
                errorEvent = new EventWaitHandle(initialState: false, EventResetMode.ManualReset);

                // SAFETY: To be audited
                unsafe
                {
                    outputOverlappedNint = (nint)AllocateOverlapped(outputEvent);
                    errorOverlappedNint = (nint)AllocateOverlapped(errorEvent);
                }

                // Error output gets index 0 so WaitAny services it first when both are signaled.
                WaitHandle[] waitHandles = [errorEvent, outputEvent];

                Decoder outputDecoder = outputEncoding.GetDecoder();
                Decoder errorDecoder = errorEncoding.GetDecoder();
                int outputCharStart = 0, outputCharEnd = 0;
                int errorCharStart = 0, errorCharEnd = 0;
                int unconsumedOutputBytesCount = 0, unconsumedErrorBytesCount = 0;
                bool outputPreambleChecked = false, errorPreambleChecked = false;

                // SAFETY: To be audited
                unsafe
                {
                    outputPending = QueueRead(outputHandle, outputPin.GetAddressOfArrayData(),
                        outputByteBuffer.Length, (NativeOverlapped*)outputOverlappedNint, outputEvent);
                    errorPending = QueueRead(errorHandle, errorPin.GetAddressOfArrayData(),
                        errorByteBuffer.Length, (NativeOverlapped*)errorOverlappedNint, errorEvent);
                }
                outputDone = !outputPending;
                errorDone = !errorPending;

                long deadline = timeoutMs >= 0 ? Environment.TickCount64 + timeoutMs : long.MaxValue;
                List<ProcessOutputLine> lines = new();

                while (!outputDone || !errorDone)
                {
                    int waitResult = TryGetRemainingTimeout(deadline, timeoutMs, out int remainingMilliseconds)
                        ? WaitHandle.WaitAny(waitHandles, remainingMilliseconds)
                        : WaitHandle.WaitTimeout;

                    if (waitResult == WaitHandle.WaitTimeout)
                    {
                        throw new TimeoutException();
                    }

                    bool isError = waitResult == 0;
                    nint currentOverlappedNint = isError ? errorOverlappedNint : outputOverlappedNint;
                    SafeFileHandle currentHandle = isError ? errorHandle : outputHandle;
                    EventWaitHandle currentEvent = isError ? errorEvent! : outputEvent!;

                    int bytesRead;
                    // SAFETY: To be audited
                    unsafe
                    {
                        bytesRead = GetOverlappedResultForPipe(currentHandle, (NativeOverlapped*)currentOverlappedNint);
                    }

                    // The in-flight read has completed and been observed; nothing is pending on this
                    // overlapped until the QueueRead call below (if any) succeeds. Use explicit
                    // branching rather than a ref local since ref locals can't span a yield point.
                    if (isError)
                    {
                        errorPending = false;
                    }
                    else
                    {
                        outputPending = false;
                    }

                    if (bytesRead > 0)
                    {
                        ReadOnlySpan<byte> bytes = new ReadOnlySpan<byte>(
                            isError ? errorByteBuffer : outputByteBuffer,
                            0,
                            (isError ? unconsumedErrorBytesCount : unconsumedOutputBytesCount) + bytesRead);

                        ref bool preambleChecked = ref (isError ? ref errorPreambleChecked : ref outputPreambleChecked);
                        ref Encoding currentEncoding = ref (isError ? ref errorEncoding : ref outputEncoding);
                        ref Decoder currentDecoder = ref (isError ? ref errorDecoder : ref outputDecoder);
                        ref int unconsumedBytesCount = ref (isError ? ref unconsumedErrorBytesCount : ref unconsumedOutputBytesCount);

                        if (!preambleChecked)
                        {
                            if (bytes.Length >= MaxEncodingBytesLength)
                            {
                                bytes = bytes.Slice(SkipPreambleOrDetectEncoding(bytes, ref currentEncoding, ref currentDecoder));
                                preambleChecked = true;
                                unconsumedBytesCount = 0;
                            }
                            else
                            {
                                unconsumedBytesCount += bytesRead;
                            }
                        }

                        if (preambleChecked)
                        {
                            DecodeBytesAndParseLines(currentDecoder, bytes,
                                ref isError ? ref errorCharBuffer : ref outputCharBuffer,
                                ref isError ? ref errorCharStart : ref outputCharStart,
                                ref isError ? ref errorCharEnd : ref outputCharEnd,
                                isError, lines);
                        }

                        // SAFETY: To be audited
                        unsafe
                        {
                            ResetOverlapped(currentEvent, (NativeOverlapped*)currentOverlappedNint);

                            byte* pinPointer = isError
                                ? (errorPin.GetAddressOfArrayData() + unconsumedErrorBytesCount)
                                : (outputPin.GetAddressOfArrayData() + unconsumedOutputBytesCount);
                            int currentByteLength = isError
                                ? errorByteBuffer.Length - unconsumedErrorBytesCount
                                : outputByteBuffer.Length - unconsumedOutputBytesCount;

                            if (QueueRead(currentHandle, pinPointer,
                                currentByteLength,
                                (NativeOverlapped*)currentOverlappedNint, currentEvent))
                            {
                                if (isError)
                                {
                                    errorPending = true;
                                }
                                else
                                {
                                    outputPending = true;
                                }
                            }
                            else
                            {
                                bytesRead = 0; // EOF during QueueRead
                            }
                        }
                    }

                    if (bytesRead == 0) // EOF
                    {
                        if (isError)
                        {
                            errorDone = FlushDecoderAndEmitRemainingChars(errorPreambleChecked, errorEncoding, errorDecoder, errorByteBuffer.AsSpan(0, unconsumedErrorBytesCount),
                                ref errorCharBuffer, ref errorCharStart, ref errorCharEnd, isError, lines);
                        }
                        else
                        {
                            outputDone = FlushDecoderAndEmitRemainingChars(outputPreambleChecked, outputEncoding, outputDecoder, outputByteBuffer.AsSpan(0, unconsumedOutputBytesCount),
                                ref outputCharBuffer, ref outputCharStart, ref outputCharEnd, isError, lines);
                        }

                        currentEvent.Reset();
                    }

                    // Yield parsed lines outside of any unsafe or ref-local scope.
                    foreach (ProcessOutputLine line in lines)
                    {
                        yield return line;
                    }

                    lines.Clear();
                }
            }
            finally
            {
                // SAFETY: To be audited
                unsafe
                {
                    if (outputOverlappedNint != 0)
                    {
                        CancelPendingIOIfNeeded(outputHandle, outputPending, (NativeOverlapped*)outputOverlappedNint);
                        NativeMemory.Free((void*)outputOverlappedNint);
                    }

                    if (errorOverlappedNint != 0)
                    {
                        CancelPendingIOIfNeeded(errorHandle, errorPending, (NativeOverlapped*)errorOverlappedNint);
                        NativeMemory.Free((void*)errorOverlappedNint);
                    }
                }

                if (outputRefAdded)
                {
                    outputHandle.DangerousRelease();
                }

                if (errorRefAdded)
                {
                    errorHandle.DangerousRelease();
                }

                outputEvent?.Dispose();
                errorEvent?.Dispose();
                outputPin.Dispose();
                errorPin.Dispose();

                ArrayPool<byte>.Shared.Return(outputByteBuffer);
                ArrayPool<byte>.Shared.Return(errorByteBuffer);
                ArrayPool<char>.Shared.Return(outputCharBuffer);
                ArrayPool<char>.Shared.Return(errorCharBuffer);
            }
        }

        /// <summary>
        /// Reads from both standard output and standard error pipes using Windows overlapped IO
        /// with wait handles for single-threaded synchronous multiplexing.
        /// </summary>
        private static void ReadPipes(
            SafeFileHandle outputHandle,
            SafeFileHandle errorHandle,
            int timeoutMs,
            ref byte[] outputBuffer,
            ref int outputBytesRead,
            ref byte[] errorBuffer,
            ref int errorBytesRead)
        {
            PinnedGCHandle<byte[]> outputPin = default, errorPin = default;
            NativeOverlapped* outputOverlapped = null, errorOverlapped = null;
            EventWaitHandle? outputEvent = null, errorEvent = null;
            bool outputDone = true, errorDone = true;
            // Tracks whether a ReadFile is actually outstanding on each overlapped, independent of
            // outputDone/errorDone (which track end-of-stream). A stream can be "not done" while
            // nothing is pending, e.g. if QueueRead throws right after the overlapped was reset.
            // CancelPendingIOIfNeeded in the finally block must only act when this is true.
            bool outputPending = false, errorPending = false;

            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    outputPin = new PinnedGCHandle<byte[]>(outputBuffer);
                    errorPin = new PinnedGCHandle<byte[]>(errorBuffer);

                    outputEvent = new EventWaitHandle(initialState: false, EventResetMode.ManualReset);
                    errorEvent = new EventWaitHandle(initialState: false, EventResetMode.ManualReset);

                    outputOverlapped = AllocateOverlapped(outputEvent);
                    errorOverlapped = AllocateOverlapped(errorEvent);
                }

                // Error output gets index 0 so WaitAny services it first when both are signaled.
                WaitHandle[] waitHandles = [errorEvent, outputEvent];

                // Issue initial reads.
                // SAFETY: To be audited
                unsafe
                {
                    outputPending = QueueRead(outputHandle, outputPin.GetAddressOfArrayData(), outputBuffer.Length, outputOverlapped, outputEvent);
                    errorPending = QueueRead(errorHandle, errorPin.GetAddressOfArrayData(), errorBuffer.Length, errorOverlapped, errorEvent);
                }
                outputDone = !outputPending;
                errorDone = !errorPending;

                long deadline = timeoutMs >= 0
                    ? Environment.TickCount64 + timeoutMs
                    : long.MaxValue;

                while (!outputDone || !errorDone)
                {

                    int waitResult = TryGetRemainingTimeout(deadline, timeoutMs, out int remainingMilliseconds)
                        ? WaitHandle.WaitAny(waitHandles, remainingMilliseconds)
                        : WaitHandle.WaitTimeout;

                    if (waitResult == WaitHandle.WaitTimeout)
                    {
                        throw new TimeoutException();
                    }

                    bool isError = waitResult == 0;
                    NativeOverlapped* currentOverlapped = isError ? errorOverlapped : outputOverlapped;
                    SafeFileHandle currentHandle = isError ? errorHandle : outputHandle;
                    ref int totalBytesRead = ref (isError ? ref errorBytesRead : ref outputBytesRead);
                    ref byte[] currentBuffer = ref (isError ? ref errorBuffer : ref outputBuffer);
                    EventWaitHandle currentEvent = isError ? errorEvent : outputEvent;
                    ref bool currentPending = ref (isError ? ref errorPending : ref outputPending);

                    int bytesRead;
                    // SAFETY: To be audited
                    unsafe
                    {
                        bytesRead = GetOverlappedResultForPipe(currentHandle, currentOverlapped);
                    }

                    // The in-flight read has completed and been observed; nothing is pending on this
                    // overlapped until the QueueRead call below (if any) succeeds.
                    currentPending = false;

                    if (bytesRead > 0)
                    {
                        totalBytesRead += bytesRead;

                        if (totalBytesRead == currentBuffer.Length)
                        {
                            ref PinnedGCHandle<byte[]> currentPin = ref (isError ? ref errorPin : ref outputPin);

                            RentLargerBuffer(ref currentBuffer, totalBytesRead);

                            // SAFETY: To be audited
                            unsafe
                            {
                                currentPin.Target = currentBuffer;
                            }
                        }

                        // Reset the event and overlapped for next read.

                        byte* pinPointer;
                        // SAFETY: To be audited
                        unsafe
                        {
                            ResetOverlapped(currentEvent, currentOverlapped);
                            pinPointer = isError ? errorPin.GetAddressOfArrayData() : outputPin.GetAddressOfArrayData();
                        }
                        // SAFETY: To be audited
                        unsafe
                        {
                            if (QueueRead(currentHandle, pinPointer + totalBytesRead,
                                currentBuffer.Length - totalBytesRead, currentOverlapped, currentEvent))
                            {
                                currentPending = true;
                            }
                            else
                            {
                                if (isError)
                                {
                                    errorDone = true;
                                }
                                else
                                {
                                    outputDone = true;
                                }

                                // Ensure WaitAny won't trigger on this stale handle.
                                currentEvent.Reset();
                            }
                        }
                    }
                    else
                    {
                        // EOF: pipe write end was closed.
                        if (isError)
                        {
                            errorDone = true;
                        }
                        else
                        {
                            outputDone = true;
                        }

                        // Reset the event so WaitAny won't trigger on this stale handle.
                        currentEvent.Reset();
                    }
                }
            }
            finally
            {
                if (outputOverlapped is not null)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        CancelPendingIOIfNeeded(outputHandle, outputPending, outputOverlapped);
                    }
                    NativeMemory.Free(outputOverlapped);
                }

                if (errorOverlapped is not null)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        CancelPendingIOIfNeeded(errorHandle, errorPending, errorOverlapped);
                    }
                    NativeMemory.Free(errorOverlapped);
                }

                outputEvent?.Dispose();
                errorEvent?.Dispose();
                outputPin.Dispose();
                errorPin.Dispose();
            }
        }

        /// <summary>
        /// Reads a single pipe until EOF using overlapped IO.
        /// Throws <see cref="TimeoutException"/> when the timeout elapses before EOF.
        /// </summary>
        private static unsafe void ReadPipe(SafeFileHandle handle, int timeoutMs, ref byte[] buffer, ref int bytesRead)
        {
            PinnedGCHandle<byte[]> pin = default;
            NativeOverlapped* overlapped = null;
            EventWaitHandle? waitHandle = null;
            bool pending = false;

            try
            {
                pin = new PinnedGCHandle<byte[]>(buffer);
                waitHandle = new EventWaitHandle(initialState: false, EventResetMode.ManualReset);
                overlapped = AllocateOverlapped(waitHandle);

                long deadline = timeoutMs >= 0
                    ? Environment.TickCount64 + timeoutMs
                    : long.MaxValue;

                while (true)
                {
                    pending = QueueRead(handle, pin.GetAddressOfArrayData() + bytesRead, buffer.Length - bytesRead, overlapped, waitHandle);
                    if (!pending)
                    {
                        return;
                    }

                    if (!TryGetRemainingTimeout(deadline, timeoutMs, out int remainingMilliseconds) || !waitHandle.WaitOne(remainingMilliseconds))
                    {
                        throw new TimeoutException();
                    }

                    int read = GetOverlappedResultForPipe(handle, overlapped);
                    pending = false;

                    if (read == 0)
                    {
                        return;
                    }

                    bytesRead += read;

                    if (bytesRead == buffer.Length)
                    {
                        RentLargerBuffer(ref buffer, bytesRead);
                        pin.Target = buffer;
                    }

                    ResetOverlapped(waitHandle, overlapped);
                }
            }
            finally
            {
                if (overlapped is not null)
                {
                    CancelPendingIOIfNeeded(handle, pending, overlapped);
                    NativeMemory.Free(overlapped);
                }

                waitHandle?.Dispose();
                pin.Dispose();
            }
        }

        private static unsafe NativeOverlapped* AllocateOverlapped(EventWaitHandle waitHandle)
        {
            NativeOverlapped* overlapped = (NativeOverlapped*)NativeMemory.AllocZeroed((nuint)sizeof(NativeOverlapped));
            // SAFETY: To be audited
            unsafe
            {
                overlapped->EventHandle = SetLowOrderBit(waitHandle);
            }

            return overlapped;
        }

        private static unsafe void ResetOverlapped(EventWaitHandle waitHandle, NativeOverlapped* overlapped)
        {
            waitHandle.Reset();

            // SAFETY: To be audited
            unsafe
            {
                overlapped->InternalHigh = IntPtr.Zero;
                overlapped->InternalLow = IntPtr.Zero;
                overlapped->OffsetHigh = 0;
                overlapped->OffsetLow = 0;
                overlapped->EventHandle = SetLowOrderBit(waitHandle);
            }
        }

        private static unsafe int GetOverlappedResultForPipe(SafeFileHandle handle, NativeOverlapped* overlapped)
        {
            int bytesRead = 0;
            // SAFETY: To be audited
            unsafe
            {
                if (!Interop.Kernel32.GetOverlappedResult(handle, overlapped, ref bytesRead, bWait: false))
                {
                    int errorCode = Marshal.GetLastPInvokeError();
                    switch (errorCode)
                    {
                        case Interop.Errors.ERROR_HANDLE_EOF: // logically success with 0 bytes read (read at end of file)
                        case Interop.Errors.ERROR_BROKEN_PIPE: // For pipes, ERROR_BROKEN_PIPE is the normal end of the pipe.
                        case Interop.Errors.ERROR_PIPE_NOT_CONNECTED: // Named pipe server has disconnected, return 0 to match NamedPipeClientStream behaviour
                            return 0; // EOF!
                        default:
                            throw new Win32Exception(errorCode);
                    }
                }
            }

            return bytesRead;
        }

        /// <summary>
        /// Cancels a pending overlapped I/O and waits for completion before returning.
        /// <paramref name="pending"/> must reflect whether a ReadFile is actually outstanding on
        /// <paramref name="overlapped"/> (i.e. QueueRead was called and hasn't been observed via
        /// GetOverlappedResult yet), not merely whether the stream has reached EOF.
        /// </summary>
        private static unsafe void CancelPendingIOIfNeeded(SafeFileHandle handle, bool pending, NativeOverlapped* overlapped)
        {
            if (!pending)
            {
                return;
            }

            // CancelIoEx marks matching outstanding I/O requests for cancellation.
            // It does not wait for all canceled operations to complete.
            // When CancelIoEx returns true, it means that the cancel request was successfully queued.
            // SAFETY: To be audited
            unsafe
            {
                if (!Interop.Kernel32.CancelIoEx(handle, overlapped))
                {
                    // Failure has two common meanings:
                    // ERROR_NOT_FOUND (extremely common). It means:
                    // - The I/O already completed.
                    // - Or it never existed.
                    // - Or it completed between your decision and the call.
                    // Other errors indicate real failures (invalid handle, driver limitation, etc.).
                    int errorCode = Marshal.GetLastPInvokeError();
                    Debug.Assert(errorCode == Interop.Errors.ERROR_NOT_FOUND, $"CancelIoEx failed with {errorCode}.");
                }
            }

            // We must observe completion before freeing the OVERLAPPED in all the above scenarios.
            // Use bWait: true to ensure the I/O operation completes before we free the OVERLAPPED structure.
            // Per MSDN: "Do not reuse or free the OVERLAPPED structure until GetOverlappedResult returns."
            int bytesRead = 0;
            // SAFETY: To be audited
            unsafe
            {
                if (!Interop.Kernel32.GetOverlappedResult(handle, overlapped, ref bytesRead, bWait: true))
                {
                    int errorCode = Marshal.GetLastPInvokeError();
                    Debug.Assert(errorCode is Interop.Errors.ERROR_OPERATION_ABORTED or Interop.Errors.ERROR_BROKEN_PIPE, $"GetOverlappedResult failed with {errorCode}.");
                }
            }
        }

        /// <summary>
        /// Returns the event handle with the low-order bit set.
        /// Per https://learn.microsoft.com/windows/win32/api/ioapiset/nf-ioapiset-getqueuedcompletionstatus,
        /// setting the low-order bit of hEvent in the OVERLAPPED structure prevents the I/O completion
        /// from being queued to a completion port bound to the same file object. The kernel masks off
        /// the bit when signaling, so the event still works normally.
        /// </summary>
        private static nint SetLowOrderBit(EventWaitHandle waitHandle)
            => waitHandle.SafeWaitHandle.DangerousGetHandle() | 1;

        private static unsafe bool QueueRead(
            SafeFileHandle handle,
            byte* buffer,
            int bufferLength,
            NativeOverlapped* overlapped,
            EventWaitHandle waitHandle)
        {
            // SAFETY: To be audited
            unsafe
            {
                if (Interop.Kernel32.ReadFile(handle, buffer, bufferLength, IntPtr.Zero, overlapped) != 0)
                {
                    waitHandle.Set();
                    return true;
                }
            }

            int error = Marshal.GetLastPInvokeError();
            if (error == Interop.Errors.ERROR_IO_PENDING)
            {
                return true;
            }

            if (error == Interop.Errors.ERROR_BROKEN_PIPE || error == Interop.Errors.ERROR_HANDLE_EOF)
            {
                return false;
            }

            throw new Win32Exception(error);
        }
    }
}
