// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace System.Threading
{
    public sealed partial class Thread
    {
        // Event signaling that the thread has stopped
        private ManualResetEvent _stopped;

        private SafeWaitHandle GetJoinHandle() => _stopped.SafeWaitHandle;

        private WaitSubsystem.ThreadWaitInfo _waitInfo;

        // The pthread of this thread while it runs managed code, or zero. It changes under _lock,
        // except when the thread starts, while the creator thread holds _lock.
        private IntPtr _osThreadHandle;

        private ThreadPriority GetPriorityLive() => _priority;

        // Called under _lock.
        private bool SetPriorityLive(ThreadPriority priority)
        {
            IntPtr handle = _osThreadHandle;
            if (handle == IntPtr.Zero && this == t_currentThread)
            {
                // A thread that wasn't started by Thread.Start can still change its own priority.
                handle = Interop.Sys.GetCurrentThreadHandle();
            }

            return handle == IntPtr.Zero || Interop.Sys.SetThreadPriority(handle, (int)priority);
        }

        partial void InitializeOSThreadHandle()
        {
            _osThreadHandle = Interop.Sys.GetCurrentThreadHandle();

            // The thread inherits the scheduling parameters of its creator, so apply the priority even when it's Normal.
            // CoreCLR ignores OS errors while setting the priority, so do we
            Interop.Sys.SetThreadPriority(_osThreadHandle, (int)_priority);
        }

        internal WaitSubsystem.ThreadWaitInfo WaitInfo => _waitInfo;

        private void PlatformSpecificInitialize()
        {
            _waitInfo = new WaitSubsystem.ThreadWaitInfo(this);
        }

        // Platform-specific initialization of foreign threads, i.e. threads not created by Thread.Start
        private void PlatformSpecificInitializeExistingThread()
        {
            _stopped = new ManualResetEvent(false);
        }

        [UnmanagedCallersOnly]
        private static void OnThreadExit()
        {
            Thread? currentThread = t_currentThread;
            if (currentThread != null)
            {
                lock (currentThread._lock)
                {
                    currentThread._osThreadHandle = IntPtr.Zero;
                }

                // Inform the wait subsystem that the thread is exiting. For instance, this would abandon any mutexes locked by
                // the thread.
                currentThread._waitInfo.OnThreadExiting();
                StopThread(currentThread);
                currentThread.SetJoinHandle();
            }
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe delegate* unmanaged<nint, nint> GetThreadEntryPointAddress();

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern IntPtr GetDefaultStackSize();

        private unsafe bool CreateThread(GCHandle<Thread> thisThreadHandle)
        {
            // Create the Stop event before starting the thread to make sure
            // it is ready to be signaled at thread shutdown time.
            // This also avoids OOM after creating the thread.
            _stopped = new ManualResetEvent(false);

            nint stackSize = _startHelper!._maxStackSize;

            if (stackSize <= 0)
            {
                stackSize = GetDefaultStackSize();
            }

            if (!Interop.Sys.CreateThread(stackSize, GetThreadEntryPointAddress(), GCHandle<Thread>.ToIntPtr(thisThreadHandle)))
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// This is an entry point for managed threads created by application
        /// </summary>
        [UnmanagedCallersOnly(EntryPoint = "ThreadEntryPoint")]
        private static IntPtr ThreadEntryPoint(IntPtr parameter)
        {
            StartThread(parameter);
            return IntPtr.Zero;
        }

        public void Interrupt() => WaitSubsystem.Interrupt(this);
    }
}
