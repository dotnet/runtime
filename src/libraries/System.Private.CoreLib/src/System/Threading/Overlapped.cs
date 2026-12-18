// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Tracing;
using System.Runtime.InteropServices;

namespace System.Threading
{
    public class Overlapped
    {
        private IAsyncResult? _asyncResult;
        internal object? _callback; // IOCompletionCallback or IOCompletionCallbackHelper
        private unsafe NativeOverlapped* _pNativeOverlapped;
        private IntPtr _eventHandle;
        private int _offsetLow;
        private int _offsetHigh;

        public Overlapped()
        {
        }

        public Overlapped(int offsetLo, int offsetHi, IntPtr hEvent, IAsyncResult? ar)
        {
            _offsetLow = offsetLo;
            _offsetHigh = offsetHi;
            _eventHandle = hEvent;
            _asyncResult = ar;
        }

        [Obsolete("This constructor is not 64-bit compatible and has been deprecated. Use the constructor that accepts an IntPtr for the event handle instead.")]
        public Overlapped(int offsetLo, int offsetHi, int hEvent, IAsyncResult? ar)
            : this(offsetLo, offsetHi, new IntPtr(hEvent), ar)
        {
        }

        public IAsyncResult AsyncResult
        {
            get => _asyncResult!;
            set => _asyncResult = value;
        }

        public int OffsetLow
        {
            get
            {
                // SAFETY: To be audited
                unsafe
                {
                    return (_pNativeOverlapped != null) ? _pNativeOverlapped->OffsetLow : _offsetLow;
                }
            }
            set
            {
                // SAFETY: To be audited
                unsafe
                {
                    ((_pNativeOverlapped != null) ? ref _pNativeOverlapped->OffsetLow : ref _offsetLow) = value;
                }
            }
        }

        public int OffsetHigh
        {
            get
            {
                // SAFETY: To be audited
                unsafe
                {
                    return (_pNativeOverlapped != null) ? _pNativeOverlapped->OffsetHigh : _offsetHigh;
                }
            }
            set
            {
                // SAFETY: To be audited
                unsafe
                {
                    ((_pNativeOverlapped != null) ? ref _pNativeOverlapped->OffsetHigh : ref _offsetHigh) = value;
                }
            }
        }

        [Obsolete("Overlapped.EventHandle is not 64-bit compatible and has been deprecated. Use EventHandleIntPtr instead.")]
        public int EventHandle
        {
            get => EventHandleIntPtr.ToInt32();
            set => EventHandleIntPtr = new IntPtr(value);
        }

        public IntPtr EventHandleIntPtr
        {
            get
            {
                // SAFETY: To be audited
                unsafe
                {
                    return (_pNativeOverlapped != null) ? _pNativeOverlapped->EventHandle : _eventHandle;
                }
            }
            set
            {
                // SAFETY: To be audited
                unsafe
                {
                    ((_pNativeOverlapped != null) ? ref _pNativeOverlapped->EventHandle : ref _eventHandle) = value;
                }
            }
        }

        [Obsolete("This overload is not safe and has been deprecated. Use Pack(IOCompletionCallback?, object?) instead.")]
        [CLSCompliant(false)]
        public unsafe NativeOverlapped* Pack(IOCompletionCallback? iocb)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Pack(iocb, null);
            }
        }

        [CLSCompliant(false)]
        public unsafe NativeOverlapped* Pack(IOCompletionCallback? iocb, object? userData)
        {
            // SAFETY: To be audited
            unsafe
            {
                if (_pNativeOverlapped != null)
                {
                    throw new InvalidOperationException(SR.InvalidOperation_Overlapped_Pack);
                }
            }

            if (iocb != null)
            {
                ExecutionContext? ec = ExecutionContext.Capture();
                _callback = (ec != null && !ec.IsDefault) ? new IOCompletionCallbackHelper(iocb, ec) : (object)iocb;
            }
            else
            {
                _callback = null;
            }
            // SAFETY: To be audited
            unsafe
            {
                return AllocateNativeOverlapped(userData);
            }
        }

        [Obsolete("This overload is not safe and has been deprecated. Use UnsafePack(IOCompletionCallback?, object?) instead.")]
        [CLSCompliant(false)]
        public unsafe NativeOverlapped* UnsafePack(IOCompletionCallback? iocb)
        {
            // SAFETY: To be audited
            unsafe
            {
                return UnsafePack(iocb, null);
            }
        }

        [CLSCompliant(false)]
        public unsafe NativeOverlapped* UnsafePack(IOCompletionCallback? iocb, object? userData)
        {
            // SAFETY: To be audited
            unsafe
            {
                if (_pNativeOverlapped != null)
                {
                    throw new InvalidOperationException(SR.InvalidOperation_Overlapped_Pack);
                }
            }
            _callback = iocb;
            // SAFETY: To be audited
            unsafe
            {
                return AllocateNativeOverlapped(userData);
            }
        }

        /*====================================================================
        *  Unpacks an unmanaged native Overlapped struct.
        *  Unpins the native Overlapped struct
        ====================================================================*/
        [CLSCompliant(false)]
        public static unsafe Overlapped Unpack(NativeOverlapped* nativeOverlappedPtr)
        {
            ArgumentNullException.ThrowIfNull(nativeOverlappedPtr);

            // SAFETY: To be audited
            unsafe
            {
                return GetOverlappedFromNative(nativeOverlappedPtr);
            }
        }

        [CLSCompliant(false)]
        public static unsafe void Free(NativeOverlapped* nativeOverlappedPtr)
        {
            ArgumentNullException.ThrowIfNull(nativeOverlappedPtr);

            // SAFETY: To be audited
            unsafe
            {
                GetOverlappedFromNative(nativeOverlappedPtr)._pNativeOverlapped = null;
                FreeNativeOverlapped(nativeOverlappedPtr);
            }
        }

        private unsafe NativeOverlapped* AllocateNativeOverlapped(object? userData)
        {
            NativeOverlapped* pNativeOverlapped = null;
            try
            {
                nuint handleCount = 1;

                if (userData != null)
                {
                    if (userData.GetType() == typeof(object[]))
                    {
                        handleCount += (nuint)((object[])userData).Length;
                    }
                    else
                    {
                        handleCount++;
                    }
                }

                // SAFETY: To be audited
                unsafe
                {
                    pNativeOverlapped = (NativeOverlapped*)NativeMemory.Alloc(
                        (nuint)(sizeof(NativeOverlapped) + sizeof(nuint)) + handleCount * (nuint)sizeof(GCHandle));

                    GCHandleCountRef(pNativeOverlapped) = 0;

                    pNativeOverlapped->InternalLow = default;
                    pNativeOverlapped->InternalHigh = default;
                    pNativeOverlapped->OffsetLow = _offsetLow;
                    pNativeOverlapped->OffsetHigh = _offsetHigh;
                    pNativeOverlapped->EventHandle = _eventHandle;

                    GCHandleRef(pNativeOverlapped, 0) = GCHandle.Alloc(this);
                    GCHandleCountRef(pNativeOverlapped)++;

                    if (userData != null)
                    {
                        if (userData.GetType() == typeof(object[]))
                        {
                            object[] objArray = (object[])userData;
                            for (int i = 0; i < objArray.Length; i++)
                            {
                                GCHandleRef(pNativeOverlapped, (nuint)(i + 1)) = GCHandle.Alloc(objArray[i], GCHandleType.Pinned);
                                GCHandleCountRef(pNativeOverlapped)++;
                            }
                        }
                        else
                        {
                            GCHandleRef(pNativeOverlapped, 1) = GCHandle.Alloc(userData, GCHandleType.Pinned);
                            GCHandleCountRef(pNativeOverlapped)++;
                        }
                    }

                    Debug.Assert(GCHandleCountRef(pNativeOverlapped) == handleCount);

                    // Tracing needs _pNativeOverlapped to be initialized
                    _pNativeOverlapped = pNativeOverlapped;
                }

#if FEATURE_PERFTRACING
                if (NativeRuntimeEventSource.Log.IsEnabled())
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        NativeRuntimeEventSource.Log.ThreadPoolIOPack(pNativeOverlapped);
                    }
                }
#endif

                NativeOverlapped* pRet = pNativeOverlapped;
                pNativeOverlapped = null;
                return pRet;
            }
            finally
            {
                if (pNativeOverlapped != null)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        _pNativeOverlapped = null;
                        FreeNativeOverlapped(pNativeOverlapped);
                    }
                }
            }
        }

        internal static unsafe void FreeNativeOverlapped(NativeOverlapped* pNativeOverlapped)
        {
            // SAFETY: To be audited
            unsafe
            {
                nuint handleCount = GCHandleCountRef(pNativeOverlapped);

                for (nuint i = 0; i < handleCount; i++)
                    GCHandleRef(pNativeOverlapped, i).Free();

                NativeMemory.Free(pNativeOverlapped);
            }
        }

        //
        // The NativeOverlapped structure is followed by GC handle count and inline array of GC handles
        //
        private static unsafe ref nuint GCHandleCountRef(NativeOverlapped* pNativeOverlapped)
        {
            // SAFETY: To be audited
            unsafe
            {
                return ref *(nuint*)(pNativeOverlapped + 1);
            }
        }

        private static unsafe ref GCHandle GCHandleRef(NativeOverlapped* pNativeOverlapped, nuint index)
        {
            // SAFETY: To be audited
            unsafe
            {
                return ref *((GCHandle*)((nuint*)(pNativeOverlapped + 1) + 1) + index);
            }
        }

        internal static unsafe Overlapped GetOverlappedFromNative(NativeOverlapped* pNativeOverlapped)
        {
            object? target;
            // SAFETY: To be audited
            unsafe
            {
                target = GCHandleRef(pNativeOverlapped, 0).Target;
            }
            Debug.Assert(target is Overlapped);

            Overlapped overlapped = (Overlapped)target;
            // SAFETY: To be audited
            unsafe
            {
                Debug.Assert(overlapped._pNativeOverlapped == pNativeOverlapped);
            }

            return overlapped;
        }
    }
}
