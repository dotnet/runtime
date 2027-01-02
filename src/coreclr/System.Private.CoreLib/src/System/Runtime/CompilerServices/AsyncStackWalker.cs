// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace System.Runtime.CompilerServices
{
    // Publishes the runtime async layout to native code, which walks the async callstacks of suspended threads.
    internal static unsafe partial class AsyncStackWalker
    {
        // Matches AsyncStackWalkerDispatcherKind in AsyncStackWalker.h.
        internal enum DispatcherKind : uint
        {
            StateMachine = 1,
            RuntimeAsync = 2,
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Dispatcher
        {
            public ulong ThreadId;
            public ulong DispatcherId;
            public DispatcherKind Kind;
            public uint ContinuationIndex;
            public uint FrameOffset;
            public uint FrameCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Frame
        {
            public ulong MethodId;
            public long State;
        }

        // Mirrors AsyncStackWalker.h. Native code writes Timestamp and the counts.
        [StructLayout(LayoutKind.Sequential)]
        internal struct CaptureContext
        {
            public Dispatcher* Dispatchers;
            public Frame* Frames;
            public uint DispatcherCapacity;
            public uint FrameCapacity;
            public ulong Timestamp;
            public uint DispatcherCount;
            public uint FrameCount;
        }

        // Mirrors AsyncStackWalker.h. Offsets are relative to the start of AsyncDispatcherInfo or to the object's MethodTable pointer.
        [StructLayout(LayoutKind.Sequential)]
        private struct RuntimeAsyncLayout
        {
            public uint DispatcherSize;
            public uint DispatcherNextOffset;
            public uint DispatcherNextContinuationOffset;
            public uint DispatcherCurrentTaskOffset;
            public uint DispatcherContextOffset;
            public uint DispatcherCurrentContinuationOffset;
            public uint DispatcherContinuationIndexOffset;
            public uint ContinuationIndexMask;
            public uint ContinuationNextOffset;
            public uint ContinuationResumeInfoOffset;
            public uint ResumeInfoDiagnosticIPOffset;
            public uint TaskIdOffset;
        }

#if CORECLR
        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
#endif
#if NATIVEAOT
        // Native code reads this thread's thread static storage objects, so they must not move.
        [SuppressGCTransition]
#endif
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "AsyncStackWalker_Initialize")]
        private static partial void Initialize(RuntimeAsyncLayout* layout, void* tlsSlot);

        // Suspends the runtime and captures the async callstacks of all threads.
        // Returns 0 if async stack walking isn't initialized.
#if CORECLR
        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
#endif
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "AsyncStackWalker_CaptureAsyncCallstacks")]
        internal static partial int CaptureAsyncCallstacks(CaptureContext* context);

        // NativeAOT only links EventPipe, the sole consumer, when EventSource is supported.
        // CoreCLR always includes EventPipe. Without multithreading there are no other threads to capture.
#if NATIVEAOT
        private static bool IsSupported => RuntimeFeature.IsMultithreadingSupported && System.Diagnostics.Tracing.EventSource.IsSupported;
#else
        private static bool IsSupported => RuntimeFeature.IsMultithreadingSupported;
#endif

        // Called before the first capture. Publishes the runtime async layout and the AsyncDispatcherInfo.t_current location,
        // so native code can walk async callstacks without running managed code. Idempotent; callers serialize.
        // Best effort: on failure the walker stays uninitialized and CaptureAsyncCallstacks returns 0.
        internal static void Initialize()
        {
            if (!IsSupported)
            {
                return;
            }

            try
            {
                RuntimeAsyncLayout layout = GetRuntimeAsyncLayout();
                fixed (AsyncDispatcherInfo** tlsSlot = &AsyncDispatcherInfo.t_current)
                {
                    Initialize(&layout, tlsSlot);
                }
            }
            catch
            {
            }
        }

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "m_taskId")]
        private static extern ref int GetTaskIdField(Task task);

        private static uint FieldOffset(ref byte start, ref byte field) => checked((uint)Unsafe.ByteOffset(ref start, ref field));

        private static uint ObjectFieldOffset(object obj, ref byte field) => checked(FieldOffset(ref Unsafe.As<RawData>(obj).Data, ref field) + (uint)IntPtr.Size);

        private static RuntimeAsyncLayout GetRuntimeAsyncLayout()
        {
            AsyncDispatcherInfo dispatcher = default;
            ref byte dispatcherStart = ref Unsafe.As<AsyncDispatcherInfo, byte>(ref dispatcher);
            ResumeInfo resumeInfo = default;
            var continuation = new Continuation();
            Task task = Task.CompletedTask;

            fixed (ResumeInfo** pResumeInfo = &continuation.ResumeInfo)
            {
                return new RuntimeAsyncLayout
                {
                    DispatcherSize = (uint)sizeof(AsyncDispatcherInfo),
                    DispatcherNextOffset = FieldOffset(ref dispatcherStart, ref *(byte*)&dispatcher.Next),
                    DispatcherNextContinuationOffset = FieldOffset(ref dispatcherStart, ref Unsafe.As<Continuation?, byte>(ref dispatcher.NextContinuation)),
                    DispatcherCurrentTaskOffset = FieldOffset(ref dispatcherStart, ref Unsafe.As<Task?, byte>(ref dispatcher.CurrentTask)),
                    DispatcherContextOffset = FieldOffset(ref dispatcherStart, ref Unsafe.As<object?, byte>(ref dispatcher.AsyncProfilerInfo.Context)),
                    DispatcherCurrentContinuationOffset = FieldOffset(ref dispatcherStart, ref Unsafe.As<object?, byte>(ref dispatcher.AsyncProfilerInfo.CurrentContinuation)),
                    DispatcherContinuationIndexOffset = FieldOffset(ref dispatcherStart, ref Unsafe.As<uint, byte>(ref dispatcher.AsyncProfilerInfo.ContinuationIndex)),
                    ContinuationIndexMask = AsyncProfiler.ContinuationWrapper.COUNT_MASK,
                    ContinuationNextOffset = ObjectFieldOffset(continuation, ref Unsafe.As<Continuation?, byte>(ref continuation.Next)),
                    ContinuationResumeInfoOffset = ObjectFieldOffset(continuation, ref *(byte*)pResumeInfo),
                    ResumeInfoDiagnosticIPOffset = FieldOffset(ref Unsafe.As<ResumeInfo, byte>(ref resumeInfo), ref *(byte*)&resumeInfo.DiagnosticIP),
                    TaskIdOffset = ObjectFieldOffset(task, ref Unsafe.As<int, byte>(ref GetTaskIdField(task))),
                };
            }
        }
    }
}
