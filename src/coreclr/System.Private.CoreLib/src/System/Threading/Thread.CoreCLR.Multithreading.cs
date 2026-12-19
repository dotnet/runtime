// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace System.Threading
{
    public sealed partial class Thread
    {
        private const long EstimatedMemoryPressure = 20_000;

        [UnmanagedCallersOnly]
        private static unsafe void RegisterMemoryPressure(Exception* pException)
        {
            try
            {
                GC.AddMemoryPressure(EstimatedMemoryPressure);
            }
            catch (Exception ex)
            {
                *pException = ex;
            }
        }

#if !TARGET_WINDOWS
        internal WaitSubsystem.ThreadWaitInfo WaitInfo
        {
            get
            {
                return Volatile.Read(ref _waitInfo) ?? AllocateWaitInfo();

                WaitSubsystem.ThreadWaitInfo AllocateWaitInfo()
                {
                    Interlocked.CompareExchange(ref _waitInfo, new WaitSubsystem.ThreadWaitInfo(this), null!);
                    return _waitInfo;
                }
            }
        }
#endif

        // SAFETY: Reads the current thread's state.
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern safe bool CatchAtSafePoint();

        // GC Suspension is done by simply dropping into native code via p/invoke, and we reuse the p/invoke
        // mechanism for suspension. On all architectures we should have the actual stub used for the check be implemented
        // as a small assembly stub which checks the global g_TrapReturningThreads flag and tail-call to this helper
        private static void PollGC()
        {
            if (CatchAtSafePoint())
            {
                PollGCWorker();
            }
        }

        // The EventPipe stack walker recognizes this helper through the CoreLib binder
        // so leading polling frames do not obscure the managed caller.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PollGCWorker() => PollGCInternal();

        // SAFETY: No-op; only the GC transition matters.
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ThreadNative_PollGC")]
        private static safe partial void PollGCInternal();

        /// <summary>Clean up the thread when it goes away.</summary>
        ~Thread()
        {
            if (_DONT_USE_InternalThread != IntPtr.Zero)
            {
                FinalizeInternal();
                GC.RemoveMemoryPressure(EstimatedMemoryPressure);
            }
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private extern void FinalizeInternal();

        private void Initialize()
        {
            Thread _this = this;
            Initialize(ObjectHandleOnStack.Create(ref _this));
            GC.AddMemoryPressure(EstimatedMemoryPressure);
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ThreadNative_Initialize")]
        private static partial void Initialize(ObjectHandleOnStack thread);

        private static class DirectOnThreadLocalData
        {
            // Special Thread Static variable which is always allocated at the address of the Thread variable in the ThreadLocalData of the current thread
            [ThreadStatic]
            public static IntPtr pNativeThread;
        }

        /// <summary>
        /// Get the ThreadStaticBase used for this threads TLS data. This ends up being a pointer to the pNativeThread field on the ThreadLocalData,
        /// which is at a well known offset from the start of the ThreadLocalData
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        [DebuggerHidden]
        [DebuggerStepThrough]
        internal static unsafe StaticsHelpers.ThreadLocalData* GetThreadStaticsBase()
        {
            return (StaticsHelpers.ThreadLocalData*)(((byte*)Unsafe.AsPointer(ref DirectOnThreadLocalData.pNativeThread)) - sizeof(StaticsHelpers.ThreadLocalData));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Thread InitializeCurrentThread()
        {
            Thread? thread = null;
            GetCurrentThread(ObjectHandleOnStack.Create(ref thread));
            return t_currentThread = thread!;
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ThreadNative_GetCurrentThread")]
        private static partial void GetCurrentThread(ObjectHandleOnStack thread);

        partial void StartCore()
        {
            lock (this)
            {
                unsafe
                {
                    fixed (char* pThreadName = _name)
                    {
                        Exception? exception = null;
                        if (StartInternal(GetNativeHandle(), _startHelper?._maxStackSize ?? 0, _isThreadPool ? Interop.BOOL.TRUE : Interop.BOOL.FALSE, pThreadName, ObjectHandleOnStack.Create(ref exception)) == Interop.BOOL.FALSE)
                        {
                            throw new ThreadStartException(exception);
                        }
                    }
                }
            }
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ThreadNative_Start")]
        private static unsafe partial Interop.BOOL StartInternal(ThreadHandle t, int stackSize, Interop.BOOL isThreadPool, char* pThreadName, ObjectHandleOnStack exception);

        [UnmanagedCallersOnly]
        private static unsafe void StartCallback(Thread* pThread)
        {
            StartHelper? startHelper = pThread->_startHelper;
            Debug.Assert(startHelper != null);
            pThread->_startHelper = null;

            pThread->InitializeOSThreadHandle();

            startHelper.Run();

            // When this thread is about to exit, inform any subsystems that need to know.
            // For external threads that have been attached to the runtime, we'll call this
            // after the thread has been detached as it won't come through this path.
            pThread->OnThreadExited();
        }

        partial void ThreadNameChanged(string? value)
        {
            InformThreadNameChange(GetNativeHandle(), value, value?.Length ?? 0);
            GC.KeepAlive(this);
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ThreadNative_InformThreadNameChange", StringMarshalling = StringMarshalling.Utf16)]
        private static partial void InformThreadNameChange(ThreadHandle t, string? name, int len);

        [SuppressGCTransition]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ThreadNative_GetIsBackground")]
        private static partial Interop.BOOL GetIsBackground(ThreadHandle t);

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ThreadNative_SetIsBackground")]
        private static partial void SetIsBackground(ThreadHandle t, Interop.BOOL value);

        private bool GetIsBackgroundCore()
        {
            Interop.BOOL res = GetIsBackground(GetNativeHandle());
            GC.KeepAlive(this);
            return res != Interop.BOOL.FALSE;
        }

        private void SetIsBackgroundCore(bool value)
        {
            SetIsBackground(GetNativeHandle(), value ? Interop.BOOL.TRUE : Interop.BOOL.FALSE);
            GC.KeepAlive(this);
            if (!value)
            {
                _mayNeedResetForThreadPool = true;
            }
        }

        // Serializes priority changes with the start and the exit of the thread they apply to.
        // It's also taken outside user code when a thread starts and exits, so its waits can't be interrupted.
        private static readonly Lock s_priorityLock = new Lock(useTrivialWaits: true);

        private void SetPriorityCore(ThreadPriority value)
        {
            lock (s_priorityLock)
            {
                if (_isDead)
                {
                    throw new ThreadStateException(SR.ThreadState_Dead_Priority);
                }

                if (!SetPriorityLocked(value))
                {
                    throw new ThreadStateException(SR.ThreadState_SetPriorityFailed);
                }
            }

            _mayNeedResetForThreadPool = true;
        }

        // Sets the priority without throwing. Returns false if the OS rejected it.
        internal bool TrySetPriority(ThreadPriority value)
        {
            lock (s_priorityLock)
            {
                return SetPriorityLocked(value);
            }
        }

        private bool SetPriorityLocked(ThreadPriority value)
        {
#if TARGET_WINDOWS
            IntPtr handle = IntPtr.Zero;
#else
            IntPtr handle = _osThreadHandle;
#endif
            if (handle == IntPtr.Zero && this == t_currentThread)
            {
                // A thread can always change its own priority.
                handle = GetCurrentOSThreadHandle();
            }

            if (handle != IntPtr.Zero)
            {
                if (!SetOSThreadPriority(handle, (int)value))
                {
                    return false;
                }
            }
            else
            {
                // Only the runtime can keep the OS thread handle valid while the priority is applied.
                // An unstarted thread has none yet.
                ThreadHandle thread = GetNativeHandle();
                handle = AcquireOSThreadHandle(thread);
                if (handle != IntPtr.Zero)
                {
                    bool success = SetOSThreadPriority(handle, (int)value);
                    ReleaseOSThreadHandle(thread);
                    if (!success)
                    {
                        return false;
                    }
                }
                GC.KeepAlive(this);
            }

            _priority = (int)value;
            return true;
        }

#if TARGET_WINDOWS
        // The pseudo handle is only valid on the thread that gets it.
        private static IntPtr GetCurrentOSThreadHandle() => Interop.Kernel32.GetCurrentThread();

        // ThreadPriority.Lowest..Highest map to THREAD_PRIORITY_LOWEST (-2)..THREAD_PRIORITY_HIGHEST (2).
        private static bool SetOSThreadPriority(IntPtr handle, int priority) =>
            Interop.Kernel32.SetThreadPriority(handle, priority + (int)Interop.Kernel32.ThreadPriority.Lowest);
#else
        private static IntPtr GetCurrentOSThreadHandle() => Interop.Sys.GetCurrentThreadHandle();

        private static bool SetOSThreadPriority(IntPtr handle, int priority) => Interop.Sys.SetThreadPriority(handle, priority);
#endif

        // Gets the OS handle of the thread (the HANDLE on Windows, the pthread on Unix) and keeps it valid until
        // ReleaseOSThreadHandle is called. Returns zero, with nothing to release, if the thread hasn't started or has exited.
        [SuppressGCTransition]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ThreadNative_AcquireOSThreadHandle")]
        private static partial IntPtr AcquireOSThreadHandle(ThreadHandle t);

        [SuppressGCTransition]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ThreadNative_ReleaseOSThreadHandle")]
        private static partial void ReleaseOSThreadHandle(ThreadHandle t);

        // Runs on a thread started by Thread.Start before it runs user code.
        private void InitializeOSThreadHandle()
        {
            lock (s_priorityLock)
            {
                IntPtr handle = GetCurrentOSThreadHandle();
#if !TARGET_WINDOWS
                _osThreadHandle = handle;
#endif

                // On Unix, the thread inherits the scheduling parameters of its creator, so apply the priority even when it's Normal.
                // Errors while applying a priority set before the thread started are ignored.
                SetOSThreadPriority(handle, _priority);
            }
        }

#if !TARGET_WINDOWS
        private void ClearOSThreadHandle()
        {
            lock (s_priorityLock)
            {
                _osThreadHandle = IntPtr.Zero;
            }
        }
#endif

        /// <summary>Returns true if the thread is a threadpool thread.</summary>
        public bool IsThreadPoolThread
        {
            get
            {
                if (_isDead)
                {
                    throw new ThreadStateException(SR.ThreadState_Dead_State);
                }

                return _isThreadPool;
            }
            internal set
            {
                Debug.Assert(value);
                Debug.Assert(!_isDead);
                Debug.Assert(((ThreadState & ThreadState.Unstarted) != 0)
#if TARGET_WINDOWS
                    || ThreadPool.UseWindowsThreadPool
#endif
                );
                _isThreadPool = value;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void ResetFinalizerThread()
        {
            Debug.Assert(this == CurrentThread);

            if (_mayNeedResetForThreadPool)
            {
                ResetFinalizerThreadSlow();
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void ResetFinalizerThreadSlow()
        {
            Debug.Assert(this == CurrentThread);
            Debug.Assert(_mayNeedResetForThreadPool);

            _mayNeedResetForThreadPool = false;

            const string FinalizerThreadName = ".NET Finalizer";

            if (Name != FinalizerThreadName)
            {
                Name = FinalizerThreadName;
            }

            if (!IsBackground)
            {
                IsBackground = true;
            }

            if (Priority != ThreadPriority.Highest)
            {
                Priority = ThreadPriority.Highest;
            }
        }

        private ThreadState GetThreadStateCore()
        {
            ThreadState state = (ThreadState)GetThreadState(GetNativeHandle());
            GC.KeepAlive(this);
            return state;
        }

        /// <summary>
        /// An unstarted thread can be marked to indicate that it will host a
        /// single-threaded or multi-threaded apartment.
        /// </summary>
#if FEATURE_COMINTEROP_APARTMENT_SUPPORT
        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ThreadNative_GetApartmentState")]
        private static partial int GetApartmentState(ObjectHandleOnStack t);

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ThreadNative_SetApartmentState")]
        private static partial int SetApartmentState(ObjectHandleOnStack t, int state);

        public ApartmentState GetApartmentState()
        {
            Thread _this = this;
            return (ApartmentState)GetApartmentState(ObjectHandleOnStack.Create(ref _this));
        }

        private bool SetApartmentStateUnchecked(ApartmentState state, bool throwOnError)
        {
            ApartmentState retState;
            lock (this) // This lock is only needed when the this is not the current thread.
            {
                Thread _this = this;
                retState = (ApartmentState)SetApartmentState(ObjectHandleOnStack.Create(ref _this), (int)state);
            }

            // Special case where we pass in Unknown and get back MTA.
            //  Once we CoUninitialize the thread, the OS will still
            //  report the thread as implicitly in the MTA if any
            //  other thread in the process is CoInitialized.
            if ((state == ApartmentState.Unknown) && (retState == ApartmentState.MTA))
            {
                return true;
            }

            if (retState != state)
            {
                if (throwOnError)
                {
                    string msg = SR.Format(SR.Thread_ApartmentState_ChangeFailed, retState);
                    throw new InvalidOperationException(msg);
                }

                return false;
            }

            return true;
        }

        internal static bool ReentrantWaitsEnabled =>
            CurrentThread.GetApartmentState() == ApartmentState.STA;

#else // FEATURE_COMINTEROP_APARTMENT_SUPPORT
        public ApartmentState GetApartmentState() => ApartmentState.Unknown;

        private static bool SetApartmentStateUnchecked(ApartmentState state, bool throwOnError)
        {
            if (state != ApartmentState.Unknown)
            {
                if (throwOnError)
                {
                    throw new PlatformNotSupportedException(SR.PlatformNotSupported_ComInterop);
                }

                return false;
            }

            return true;
        }

        internal const bool ReentrantWaitsEnabled = false;
#endif // FEATURE_COMINTEROP_APARTMENT_SUPPORT

#if FEATURE_COMINTEROP
        public void DisableComObjectEagerCleanup()
        {
            DisableComObjectEagerCleanup(GetNativeHandle());
            GC.KeepAlive(this);
        }

        [SuppressGCTransition]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ThreadNative_DisableComObjectEagerCleanup")]
        private static partial void DisableComObjectEagerCleanup(ThreadHandle t);
#else // !FEATURE_COMINTEROP
        public void DisableComObjectEagerCleanup() { }
#endif // FEATURE_COMINTEROP

        /// <summary>
        /// Interrupts a thread that is inside a Wait(), Sleep() or Join().  If that
        /// thread is not currently blocked in that manner, it will be interrupted
        /// when it next begins to block.
        /// </summary>
        public void Interrupt()
        {
#if TARGET_UNIX || TARGET_BROWSER || TARGET_WASI
            WaitSubsystem.Interrupt(this);
#else
            Interrupt(GetNativeHandle());
            GC.KeepAlive(this);
#endif
        }

#if TARGET_WINDOWS
        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ThreadNative_Interrupt")]
        private static partial void Interrupt(ThreadHandle t);

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ThreadNative_GetOSHandle")]
        private static partial SafeWaitHandle GetOSHandle(ThreadHandle t);

        private SafeWaitHandle GetJoinHandle()
        {
            SafeWaitHandle handle = GetOSHandle(GetNativeHandle());
            GC.KeepAlive(this);
            return handle;
        }
#else
        private SafeWaitHandle GetJoinHandle()
        {
            ManualResetEvent newEvent = new ManualResetEvent(false);
            ManualResetEvent joinEvent = Interlocked.CompareExchange(ref _joinEvent, newEvent, null) ?? newEvent;
            return joinEvent.SafeWaitHandle;
        }
#endif
    }
}
