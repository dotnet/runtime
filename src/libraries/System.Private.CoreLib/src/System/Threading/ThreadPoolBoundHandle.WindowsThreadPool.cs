// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace System.Threading
{
    //
    // Implementation of ThreadPoolBoundHandle that sits on top of the Win32 ThreadPool
    //
    public sealed partial class ThreadPoolBoundHandle : IDisposable
    {
        private readonly SafeThreadPoolIOHandle? _threadPoolHandle;

        private ThreadPoolBoundHandle(SafeHandle handle, SafeThreadPoolIOHandle threadPoolHandle)
        {
            Debug.Assert(ThreadPool.UseWindowsThreadPool);

            _threadPoolHandle = threadPoolHandle;
            Handle = handle;
        }

        private static unsafe ThreadPoolBoundHandle BindHandleWindowsThreadPool(SafeHandle handle)
        {
            ArgumentNullException.ThrowIfNull(handle);

            if (handle.IsClosed || handle.IsInvalid)
                throw new ArgumentException(SR.Argument_InvalidHandle, nameof(handle));

            SafeThreadPoolIOHandle threadPoolHandle = Interop.Kernel32.CreateThreadpoolIo(handle, &OnNativeIOCompleted, IntPtr.Zero, IntPtr.Zero);
            if (threadPoolHandle.IsInvalid)
            {
                int errorCode = Marshal.GetLastWin32Error();
                if (errorCode == Interop.Errors.ERROR_INVALID_HANDLE)         // Bad handle
                    throw new ArgumentException(SR.Argument_InvalidHandle, nameof(handle));

                if (errorCode == Interop.Errors.ERROR_INVALID_PARAMETER)     // Handle already bound or sync handle
                    throw new ArgumentException(SR.Argument_AlreadyBoundOrSyncHandle, nameof(handle));

                throw Win32Marshal.GetExceptionForWin32Error(errorCode);
            }

            return new ThreadPoolBoundHandle(handle, threadPoolHandle);
        }

        private unsafe NativeOverlapped* AllocateNativeOverlappedWindowsThreadPool(IOCompletionCallback callback, object? state, object? pinData, bool flowExecutionContext)
        {
            Debug.Assert(_threadPoolHandle is not null);
            ArgumentNullException.ThrowIfNull(callback);

            bool addedRef = false;
            try
            {
                _threadPoolHandle.DangerousAddRef(ref addedRef);
                ThreadPoolBoundHandleOverlapped overlapped = new ThreadPoolBoundHandleOverlapped(callback, state, pinData, preAllocated: null, flowExecutionContext);
                overlapped._boundHandle = this;

                if (NativeRuntimeEventSource.Log.IsEnabled())
                    NativeRuntimeEventSource.Log.ThreadPoolIOEnqueue(overlapped._nativeOverlapped);

                Interop.Kernel32.StartThreadpoolIo(_threadPoolHandle);

                return overlapped._nativeOverlapped;
            }
            catch
            {
                if (addedRef)
                {
                    _threadPoolHandle.DangerousRelease();
                }
                throw;
            }
        }

        private unsafe NativeOverlapped* AllocateNativeOverlappedWindowsThreadPool(PreAllocatedOverlapped preAllocated)
        {
            Debug.Assert(_threadPoolHandle is not null);
            ArgumentNullException.ThrowIfNull(preAllocated);

            bool addedRefToHandle = false;
            bool addedRefToPreAllocated = false;
            try
            {
                _threadPoolHandle.DangerousAddRef(ref addedRefToHandle);
                addedRefToPreAllocated = preAllocated.AddRef();

                ThreadPoolBoundHandleOverlapped overlapped = preAllocated._overlapped;
                if (overlapped._boundHandle != null)
                    throw new ArgumentException(SR.Argument_PreAllocatedAlreadyAllocated, nameof(preAllocated));

                overlapped._boundHandle = this;

                if (NativeRuntimeEventSource.Log.IsEnabled())
                    NativeRuntimeEventSource.Log.ThreadPoolIOEnqueue(overlapped._nativeOverlapped);

                Interop.Kernel32.StartThreadpoolIo(_threadPoolHandle);

                return overlapped._nativeOverlapped;
            }
            catch
            {
                if (addedRefToPreAllocated)
                    preAllocated.Release();
                if (addedRefToHandle)
                    _threadPoolHandle.DangerousRelease();
                throw;
            }
        }

        private unsafe void FreeNativeOverlappedWindowsThreadPool(NativeOverlapped* overlapped)
        {
            Debug.Assert(_threadPoolHandle is not null);
            ArgumentNullException.ThrowIfNull(overlapped);

            ThreadPoolBoundHandleOverlapped data = GetOverlappedWrapper(overlapped);

            if (data._boundHandle != this)
                throw new ArgumentException(SR.Argument_NativeOverlappedWrongBoundHandle, nameof(overlapped));

            if (!data._completed)
            {
                Interop.Kernel32.CancelThreadpoolIo(_threadPoolHandle);
                _threadPoolHandle.DangerousRelease();
            }

            if (data._preAllocated != null)
                data._preAllocated.Release();
            else
                Overlapped.Free(overlapped);
        }

        [UnmanagedCallersOnly]
        private static unsafe void OnNativeIOCompleted(IntPtr instance, IntPtr context, NativeOverlapped* overlapped, uint ioResult, nuint numberOfBytesTransferred, IntPtr ioPtr)
        {
            var wrapper = ThreadPoolCallbackWrapper.Enter();

            ThreadPoolBoundHandle boundHandle = GetOverlappedWrapper(overlapped)._boundHandle ?? throw new InvalidOperationException(SR.Argument_NativeOverlappedAlreadyFree);
            Debug.Assert(boundHandle._threadPoolHandle is not null);
            boundHandle._threadPoolHandle.DangerousRelease();

            if (NativeRuntimeEventSource.Log.IsEnabled())
                NativeRuntimeEventSource.Log.ThreadPoolIODequeue(overlapped);

            IOCompletionCallbackHelper.PerformSingleIOCompletionCallback(ioResult, (uint)numberOfBytesTransferred, overlapped);
            ThreadPool.IncrementCompletedWorkItemCount();

            wrapper.Exit();
        }

        private void DisposeWindowsThreadPool()
        {
            Debug.Assert(_threadPoolHandle is not null);
            _threadPoolHandle.Dispose();
        }
    }
}
