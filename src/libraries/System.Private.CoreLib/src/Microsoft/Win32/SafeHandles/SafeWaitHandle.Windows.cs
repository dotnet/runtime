// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Threading;

namespace Microsoft.Win32.SafeHandles
{
    public sealed partial class SafeWaitHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        private WaitCompletionPacket? _reusableWaitCompletionPacket;

        protected override bool ReleaseHandle()
        {
            if (!ThreadPool.UseWindowsThreadPool)
            {
                Interlocked.Exchange(ref _reusableWaitCompletionPacket, null)?.Dispose();
            }
            return Interop.Kernel32.CloseHandle(handle);
        }

        internal WaitCompletionPacket GetWaitCompletionPacket()
        {
            WaitCompletionPacket packet = Interlocked.Exchange(ref _reusableWaitCompletionPacket, null) ?? new();
            packet.BindHandle(this);
            return packet;
        }

        internal void TryToReuse(WaitCompletionPacket packet)
        {
            packet.UnbindHandle();
            if (Interlocked.CompareExchange(ref _reusableWaitCompletionPacket, packet, null) is not null)
            {
                packet.Dispose();
            }
            else if (IsClosed)
            {
                Interlocked.Exchange(ref _reusableWaitCompletionPacket, null)?.Dispose();
            }
        }

        internal sealed unsafe class WaitCompletionPacket
        {
            private static readonly TimerCallback s_timerCallback = OnTimeout;

            private readonly SafeWaitCompletionPacketHandle _completionPacketHandle;

            private readonly Lock _lock = new Lock();

            private readonly PreallocatedWaitCompletionPacketOverlapped _overlapped;

            private Timer? _timer;

            private TimerState? _timerState;

            private bool _waitPending, _canceled;

            private RegisteredWaitHandle? _registeredWaitHandle;

            private uint _timeout;

            private bool _repeating;

            private SafeWaitHandle? _handle; // null while the instance is cached for reuse

            internal WaitCompletionPacket()
            {
                try
                {
                    _overlapped = PreallocatedWaitCompletionPacketOverlapped.UnsafeCreate(this);

                    uint status = Interop.NtDll.NtCreateWaitCompletionPacket(
                        out _completionPacketHandle,
                        Interop.NtDll.DesiredAccess.FILE_GENERIC_ALL,
                        null);
                    if (!Interop.StatusOptions.NT_SUCCESS(status))
                    {
                        Interop.NtDll.ThrowExceptionForNtStatus(status);
                    }
                }
                catch
                {
                    _overlapped?.Dispose();
                    _completionPacketHandle?.Dispose();
                    _lock.Dispose();
                    GC.SuppressFinalize(this);
                    throw;
                }
            }

            internal void BindHandle(SafeWaitHandle handle)
            {
                Debug.Assert(_handle is null);
                bool refAdded = false;
                try
                {
                    handle.DangerousAddRef(ref refAdded);
                    _handle = handle;
                }
                catch (Exception)
                {
                    if (refAdded)
                    {
                        handle.DangerousRelease();
                    }
                    Dispose();
                    throw;
                }
            }

            internal void UnbindHandle()
            {
                Debug.Assert(_handle is not null);
                _handle.DangerousRelease();
                _handle = null;
            }

            internal void StartWait(RegisteredWaitHandle registeredWaitHandle)
            {
                bool returnToHandle = false;
                Lock.Scope lockScope = _lock.EnterScope();
                try
                {
                    _registeredWaitHandle = registeredWaitHandle;
                    _timeout = (uint)registeredWaitHandle.TimeoutDurationMs;
                    _repeating = registeredWaitHandle.Repeating;
                    RestartWait(ref returnToHandle);
                    if (NativeRuntimeEventSource.Log.IsEnabled())
                    {
                        NativeRuntimeEventSource.Log.ThreadPoolIOEnqueue(registeredWaitHandle);
                    }
                }
                finally
                {
                    lockScope.Dispose();
                    if (returnToHandle)
                    {
                        TryToReuse();
                    }
                }
            }

            private void RestartTimer()
            {
                Debug.Assert(_lock.IsHeldByCurrentThread);
                StopTimer();
                if (_timeout != Timeout.UnsignedInfinite)
                {
                    TimerState state = new TimerState(this);
                    _timerState = state;
                    _timer = new Timer(s_timerCallback, state, _timeout, Timeout.UnsignedInfinite, flowExecutionContext: false);
                }
            }

            private void StopTimer()
            {
                Debug.Assert(_lock.IsHeldByCurrentThread);
                _timerState = null;
                _timer?.Dispose();
                _timer = null;
            }

            private void RestartWait(ref bool returnToHandle)
            {
                Debug.Assert(_lock.IsHeldByCurrentThread);
                try
                {
                    StopTimer();
                    Debug.Assert(_handle is not null);
                    NativeOverlapped* nativeOverlapped = _overlapped.AllocateNativeOverlapped();
                    try
                    {
                        uint status = Interop.NtDll.NtAssociateWaitCompletionPacket(
                            _completionPacketHandle,
                            PortableThreadPool.ThreadPoolInstance.SelectIOCompletionPortForRegister(),
                            _handle,
                            null,
                            nativeOverlapped,
                            0,
                            0,
                            null);
                        if (status == Interop.StatusOptions.STATUS_INVALID_PARAMETER_3)
                        {
                            // If the handle parameter is invalid, it might mean that the handle was a mutex.
                            // We can't reliably know that, so throw an InvalidOperationException for symmetry
                            // with the managed wait subsystem.
                            throw new InvalidOperationException(SR.RegisteredWaitHandle_CannotRegisterWaitCallback,
                                new Win32Exception((int)Interop.NtDll.RtlNtStatusToDosError((int)status)));
                        }
                        if (!Interop.StatusOptions.NT_SUCCESS(status))
                        {
                            Interop.NtDll.ThrowExceptionForNtStatus(status);
                        }
                    }
                    catch
                    {
                        _overlapped.FreeNativeOverlapped();
                        throw;
                    }
                    _waitPending = true;
                    RestartTimer();
                }
                catch
                {
                    returnToHandle = AbortWait();
                    throw;
                }
            }

            internal void OnCompletion()
            {
                bool runCallback = false, returnToHandle = false;
                RegisteredWaitHandle registeredWaitHandle;
                Lock.Scope lockScope = _lock.EnterScope();
                try
                {
                    registeredWaitHandle = _registeredWaitHandle!;
                    Debug.Assert(_waitPending);
                    _waitPending = false;
                    runCallback = !_canceled;
                    if (_repeating && !_canceled)
                    {
                        RestartWait(ref returnToHandle);
                    }
                    if (runCallback)
                    {
                        registeredWaitHandle.RequestCallback();
                    }
                    if (!_waitPending)
                    {
                        FinishWait();
                        returnToHandle = true;
                    }
                }
                finally
                {
                    lockScope.Dispose();
                    if (returnToHandle)
                    {
                        TryToReuse();
                    }
                }

                if (runCallback)
                {
                    PortableThreadPool.CompleteWait(registeredWaitHandle, timedOut: false);
                }
            }

            private static void OnTimeout(object? state)
            {
                TimerState timerState = (TimerState)state!;
                timerState.Packet.OnTimeout(timerState);
            }

            private void OnTimeout(TimerState timerState)
            {
                bool returnToHandle = false;
                RegisteredWaitHandle registeredWaitHandle;
                Lock.Scope lockScope = _lock.EnterScope();
                try
                {
                    if (_timerState != timerState)
                    {
                        return;
                    }
                    registeredWaitHandle = _registeredWaitHandle!;
                    Debug.Assert(_waitPending && !_canceled);
                    if (_repeating)
                    {
                        try
                        {
                            RestartTimer();
                        }
                        catch
                        {
                            returnToHandle = AbortWait();
                            throw;
                        }
                    }
                    else
                    {
                        StopTimer();
                        returnToHandle = CancelCore();
                        // If the wait callback is right around the corner, have that run instead.
                        if (!returnToHandle)
                        {
                            return;
                        }
                        _canceled = true;
                    }
                    registeredWaitHandle.RequestCallback();
                    if (returnToHandle)
                    {
                        FinishWait();
                    }
                }
                finally
                {
                    lockScope.Dispose();
                    if (returnToHandle)
                    {
                        TryToReuse();
                    }
                }

                // When timing out, queue the callback to the thread pool because if it calls
                // Unregister, we would deadlock waiting for the timer callback to finish.
                ThreadPool.UnsafeQueueHighPriorityWorkItemInternal(
                    new CompleteWaitThreadPoolWorkItem(registeredWaitHandle, timedOut: true));
            }

            internal void CancelWait(RegisteredWaitHandle registeredWaitHandle)
            {
                bool returnToHandle = false;
                lock (_lock)
                {
                    if (_registeredWaitHandle != registeredWaitHandle || !_waitPending)
                    {
                        return;
                    }
                    _canceled = true;
                    StopTimer();
                    if (CancelCore())
                    {
                        FinishWait();
                        returnToHandle = true;
                    }
                }

                if (returnToHandle)
                {
                    TryToReuse();
                }
            }

            private bool AbortWait()
            {
                Debug.Assert(_lock.IsHeldByCurrentThread);
                _canceled = true;
                StopTimer();
                if (CancelCore())
                {
                    FinishWait();
                    return true;
                }
                return false;
            }

            private bool CancelCore()
            {
                Debug.Assert(_lock.IsHeldByCurrentThread);
                if (!_waitPending)
                {
                    return true;
                }
                uint status = Interop.NtDll.NtCancelWaitCompletionPacket(
                    _completionPacketHandle,
                    // We don't need to attempt removing the wait from the IOCP if it's already been queued,
                    // because we will handle the completion arriving afterwards, and will already not invoke
                    // the callback if the wait has been canceled.
                    Interop.BOOLEAN.FALSE);
                if (status == Interop.StatusOptions.STATUS_SUCCESS)
                {
                    _waitPending = false;
                    _overlapped.FreeNativeOverlapped();
                    return true;
                }
                Debug.Assert(status is Interop.StatusOptions.STATUS_CANCELLED or Interop.StatusOptions.STATUS_PENDING);
                return false;
            }

            private void FinishWait()
            {
                Debug.Assert(_lock.IsHeldByCurrentThread);
                Debug.Assert(!_waitPending);
                StopTimer();
                _registeredWaitHandle?.OnWaitPacketReleasedPortable();
                _registeredWaitHandle = null;
                _canceled = false;
            }

            ~WaitCompletionPacket()
            {
                Dispose(false);
            }

            internal void Dispose()
            {
                Dispose(true);
                GC.SuppressFinalize(this);
            }

            private void Dispose(bool disposing)
            {
                if (disposing)
                {
                    // Do not dispose _lock, because it might be acquired by a stray timer callback.
                    _completionPacketHandle?.Dispose();
                    _timer?.Dispose();
                    _overlapped?.Dispose();
                }
                // The packed overlapped roots its owner, so it must also be freed during finalization.
                _handle?.DangerousRelease();
                _handle = null;
                // A concurrent unregister may still hold this packet and need its lock.
            }

            private void TryToReuse()
            {
                Debug.Assert(!_lock.IsHeldByCurrentThread);
                Debug.Assert(_handle is not null);
                _handle.TryToReuse(this);
            }

            private sealed class TimerState(WaitCompletionPacket packet)
            {
                internal WaitCompletionPacket Packet { get; } = packet;
            }
        }

        private sealed unsafe class PreallocatedWaitCompletionPacketOverlapped : IDeferredDisposable
        {
            private DeferredDisposableLifetime<PreallocatedWaitCompletionPacketOverlapped> _lifetime;

            private readonly WaitCompletionPacket _packet;

            private NativeOverlapped* _nativeOverlapped;

            private static void OnCompletion(uint errorCode, uint numberOfBytesTransferred, NativeOverlapped* nativeOverlapped)
            {
                PreallocatedWaitCompletionPacketOverlapped? state = OverlappedInstance.Unpack(nativeOverlapped).State;
                Debug.Assert(state is not null);
                WaitCompletionPacket? packet = state._packet;
                Debug.Assert(packet is not null);
                state.FreeNativeOverlapped();
                packet.OnCompletion();
            }

            private PreallocatedWaitCompletionPacketOverlapped(WaitCompletionPacket packet)
            {
                _packet = packet;
                _nativeOverlapped = new OverlappedInstance().UnsafePack(OnCompletion, userData: null);
            }

            public void Dispose()
            {
                _lifetime.Dispose(this);
                GC.SuppressFinalize(this);
            }

            ~PreallocatedWaitCompletionPacketOverlapped()
            {
                Dispose();
            }

            public NativeOverlapped* AllocateNativeOverlapped()
            {
                _lifetime.AddRef();
                OverlappedInstance ov = OverlappedInstance.Unpack(_nativeOverlapped);
                Debug.Assert(ov.State is null, "Cannot allocate a NativeOverlapped more than once at the same time.");
                ov.State = this;
                return _nativeOverlapped;
            }

            public void FreeNativeOverlapped()
            {
                OverlappedInstance ov = OverlappedInstance.Unpack(_nativeOverlapped);
                Debug.Assert(ov.State is not null, "Cannot free a NativeOverlapped that was not allocated.");
                ov.State = null;
                _lifetime.Release(this);
            }

            void IDeferredDisposable.OnFinalRelease(bool disposed)
            {
                if (disposed && _nativeOverlapped is not null)
                {
                    Overlapped.Free(_nativeOverlapped);
                    _nativeOverlapped = null;
                }
            }

            public static PreallocatedWaitCompletionPacketOverlapped UnsafeCreate(WaitCompletionPacket packet) => new(packet);

            private sealed class OverlappedInstance : Overlapped
            {
                // The state is only set while the NativeOverlapped is in use, in order to allow it to be
                // finalized (this instance is rooted by the packed overlapped's GC handle).
                public PreallocatedWaitCompletionPacketOverlapped? State { get; set; }

                public static new OverlappedInstance Unpack(NativeOverlapped* nativeOverlapped) =>
                    ((OverlappedInstance)Overlapped.Unpack(nativeOverlapped));
            }
        }
    }
}
