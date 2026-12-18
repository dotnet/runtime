// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

#if NATIVEAOT
using Internal.Runtime;
#else
using System.Diagnostics.CodeAnalysis;
using System.Runtime.ExceptionServices;
#endif

// Disable: Filter expression is a constant. We know. We just can't do an unfiltered catch.
#pragma warning disable 7095

namespace System.Runtime
{
    internal static partial class EH
    {
        internal static UIntPtr MaxSP
        {
            get
            {
                return (UIntPtr)(void*)(-1);
            }
        }

        private enum RhEHClauseKind
        {
            RH_EH_CLAUSE_TYPED = 0,
            RH_EH_CLAUSE_FAULT = 1,
            RH_EH_CLAUSE_FILTER = 2,
            RH_EH_CLAUSE_UNUSED = 3,
        }

        private struct RhEHClause
        {
            internal RhEHClauseKind _clauseKind;
            internal uint _tryStartOffset;
            internal uint _tryEndOffset;
            internal unsafe byte* _filterAddress;
            internal unsafe byte* _handlerAddress;
            internal unsafe void* _pTargetType;
#if !NATIVEAOT
            internal bool _isSameTry;
#endif

            ///<summary>
            /// We expect the stackwalker to adjust return addresses to point at 'return address - 1' so that we
            /// can use an interval here that is closed at the start and open at the end.  When a hardware fault
            /// occurs, the IP is pointing at the start of the instruction and will not be adjusted by the
            /// stackwalker.  Therefore, it will naturally work with an interval that has a closed start and open
            /// end.
            ///</summary>
            public bool ContainsCodeOffset(uint codeOffset)
            {
                return ((codeOffset >= _tryStartOffset) &&
                        (codeOffset < _tryEndOffset));
            }
        }

        [StructLayout(LayoutKind.Explicit, Size = AsmOffsets.SIZEOF__EHEnum)]
        private struct EHEnum
        {
            [FieldOffset(0)]
            private unsafe IntPtr _dummy; // For alignment
        }

        internal struct MethodRegionInfo
        {
            internal unsafe byte* _hotStartAddress;
            internal nuint _hotSize;
            internal unsafe byte* _coldStartAddress;
            internal nuint _coldSize;
        }

#pragma warning disable IDE0060
        // This is a fail-fast function used by the runtime as a last resort that will terminate the process with
        // as little effort as possible. No guarantee is made about the semantics of this fail-fast.
#if !NATIVEAOT
        [DoesNotReturn]
#endif
        internal static void FallbackFailFast(RhFailFastReason reason, object? unhandledException)
        {
#if NATIVEAOT
            // SAFETY: To be audited
            unsafe
            {
                InternalCalls.RhpFallbackFailFast();
            }
#else
            // TODO-NewEH: Debugging the FailFasts is difficult, debugger doesn't stop here, but
            // only after the process exits. The Debugger.Break() is a temporary solution to
            // help during development. Figure out how to do it properly.
            System.Diagnostics.Debugger.Break();
            Environment.FailFast(reason.ToString());
#endif
        }
#pragma warning restore IDE0060

        // Given an address pointing somewhere into a managed module, get the classlib-defined fail-fast
        // function and invoke it.  Any failure to find and invoke the function, or if it returns, results in
        // MRT-defined fail-fast behavior.
#if !NATIVEAOT
        [DoesNotReturn]
#endif
        internal static void FailFastViaClasslib(RhFailFastReason reason, object? unhandledException,
            IntPtr classlibAddress)
        {
#if NATIVEAOT
            // Find the classlib function that will fail fast. This is a RuntimeExport function from the
            // classlib module, and is therefore managed-callable.
            IntPtr pFailFastFunction;
            // SAFETY: To be audited
            unsafe
            {
                pFailFastFunction = (IntPtr)InternalCalls.RhpGetClasslibFunctionFromCodeAddress(classlibAddress,
                                                                               ClassLibFunctionId.FailFast);
            }

            if (pFailFastFunction == IntPtr.Zero)
            {
                // The classlib didn't provide a function, so we fail our way...
                FallbackFailFast(reason, unhandledException);
            }

            try
            {
                // Invoke the classlib fail fast function.
                // SAFETY: To be audited
                unsafe
                {
                    ((delegate*<RhFailFastReason, object, IntPtr, IntPtr, void>)pFailFastFunction)
                        (reason, unhandledException, IntPtr.Zero, IntPtr.Zero);
                }
            }
            catch when (true)
            {
                // disallow all exceptions leaking out of callbacks
            }

            // The classlib's function should never return and should not throw. If it does, then we fail our way...
#endif
            FallbackFailFast(reason, unhandledException);
        }

#if TARGET_WINDOWS

#if TARGET_AMD64
        [StructLayout(LayoutKind.Explicit, Size = 0x4d0)]
#elif TARGET_X86
        [StructLayout(LayoutKind.Explicit, Size = 0x2cc)]
#elif TARGET_ARM64
        [StructLayout(LayoutKind.Explicit, Size = 0x390)]
#endif
        private struct OSCONTEXT
        {
        }

        internal static unsafe void* PointerAlign(void* ptr, int alignmentInBytes)
        {
            int alignMask = alignmentInBytes - 1;
            return (void*)((((nint)ptr) + alignMask) & ~alignMask);
        }

#endif // TARGET_WINDOWS

#if NATIVEAOT
        private static void OnFirstChanceExceptionViaClassLib(object exception)
        {
            IntPtr pOnFirstChanceFunction;
            // SAFETY: To be audited
            unsafe
            {
                pOnFirstChanceFunction =
                    (IntPtr)InternalCalls.RhpGetClasslibFunctionFromEEType(exception.GetMethodTable(), ClassLibFunctionId.OnFirstChance);
            }

            if (pOnFirstChanceFunction == IntPtr.Zero)
            {
                return;
            }

            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    ((delegate*<object, void>)pOnFirstChanceFunction)(exception);
                }
            }
            catch when (true)
            {
                // disallow all exceptions leaking out of callbacks
            }
        }
#endif // NATIVEAOT

        private static void OnUnhandledExceptionViaClassLib(object exception)
        {
#if NATIVEAOT
            IntPtr pOnUnhandledExceptionFunction;
            // SAFETY: To be audited
            unsafe
            {
                pOnUnhandledExceptionFunction =
                    (IntPtr)InternalCalls.RhpGetClasslibFunctionFromEEType(exception.GetMethodTable(), ClassLibFunctionId.OnUnhandledException);
            }

            if (pOnUnhandledExceptionFunction == IntPtr.Zero)
            {
                return;
            }

            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    ((delegate*<object, void>)pOnUnhandledExceptionFunction)(exception);
                }
            }
            catch when (true)
            {
                // disallow all exceptions leaking out of callbacks
            }
#else
            Debug.Fail("Unhandled exceptions should be processed by the native runtime only");
#endif
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void UnhandledExceptionFailFastViaClasslib(
            RhFailFastReason reason, object unhandledException, IntPtr classlibAddress, ref ExInfo exInfo)
        {
#if NATIVEAOT
            IntPtr pFailFastFunction;
            // SAFETY: To be audited
            unsafe
            {
                pFailFastFunction =
                    (IntPtr)InternalCalls.RhpGetClasslibFunctionFromCodeAddress(classlibAddress, ClassLibFunctionId.FailFast);
            }

            if (pFailFastFunction == IntPtr.Zero)
            {
                FailFastViaClasslib(
                    reason,
                    unhandledException,
                    classlibAddress);
            }

#if TARGET_WINDOWS
            // 16-byte align the context.  This is overkill on x86 and ARM, but simplifies things slightly.
            const int contextAlignment = 16;
            byte* pbBuffer = stackalloc byte[sizeof(OSCONTEXT) + contextAlignment];
            void* pContext;
            // SAFETY: To be audited
            unsafe
            {
                pContext = PointerAlign(pbBuffer, contextAlignment);

                InternalCalls.RhpCopyContextFromExInfo(pContext, sizeof(OSCONTEXT), exInfo._pExContext);
            }
#else
            void* pContext = null; // Fatal crash handler does not use the context on non-Windows
#endif

            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    ((delegate*<RhFailFastReason, object, IntPtr, void*, void>)pFailFastFunction)
                        (reason, unhandledException, exInfo._pExContext->IP, pContext);
                }
            }
            catch when (true)
            {
                // disallow all exceptions leaking out of callbacks
            }

            // The classlib's function should never return and should not throw. If it does, then we fail our way...
            FallbackFailFast(reason, unhandledException);
#else
            FailFastViaClasslib(
                reason,
                unhandledException,
                classlibAddress);
#endif
        }

        private enum RhEHFrameType
        {
            RH_EH_FIRST_FRAME = 1,
            RH_EH_FIRST_RETHROW_FRAME = 2,
        }

        [StackTraceHidden]
        [DebuggerHidden]
        private static void AppendExceptionStackFrameViaClasslib(object exception, IntPtr ip,
            UIntPtr sp, ref ExInfo exInfo,
            ref bool isFirstRethrowFrame, ref bool isFirstFrame)
        {
            int flags = (isFirstFrame ? (int)RhEHFrameType.RH_EH_FIRST_FRAME : 0) |
                        (isFirstRethrowFrame ? (int)RhEHFrameType.RH_EH_FIRST_RETHROW_FRAME : 0);
#if NATIVEAOT
            IntPtr pAppendStackFrame;
            // SAFETY: To be audited
            unsafe
            {
                pAppendStackFrame = (IntPtr)InternalCalls.RhpGetClasslibFunctionFromCodeAddress(ip,
                    ClassLibFunctionId.AppendExceptionStackFrame);
            }

            if (pAppendStackFrame != IntPtr.Zero)
            {
                try
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        ((delegate*<object, IntPtr, int, void>)pAppendStackFrame)(exception, ip, flags);
                    }
                }
                catch when (true)
                {
                    // disallow all exceptions leaking out of callbacks
                }

                // Clear flags only if we called the function
                isFirstRethrowFrame = false;
                isFirstFrame = false;
            }
#else
            fixed (EH.ExInfo* pExInfo = &exInfo)
            {
                // SAFETY: To be audited
                unsafe
                {
                    InternalCalls.RhpAppendExceptionStackFrame(ObjectHandleOnStack.Create(ref exception), ip, sp, flags, pExInfo);
                }
            }

            // Clear flags only if we called the function
            isFirstRethrowFrame = false;
            isFirstFrame = false;
#endif
        }

        // Given an ExceptionID and an address pointing somewhere into a managed module, get
        // an exception object of a type that the module containing the given address will understand.
        // This finds the classlib-defined GetRuntimeException function and asks it for the exception object.
        internal static Exception GetClasslibException(ExceptionIDs id, IntPtr address)
        {
#if NATIVEAOT
            // Find the classlib function that will give us the exception object we want to throw. This
            // is a RuntimeExport function from the classlib module, and is therefore managed-callable.
            IntPtr pGetRuntimeExceptionFunction;
            // SAFETY: To be audited
            unsafe
            {
                pGetRuntimeExceptionFunction =
                    (IntPtr)InternalCalls.RhpGetClasslibFunctionFromCodeAddress(address, ClassLibFunctionId.GetRuntimeException);
            }

            // Return the exception object we get from the classlib.
            Exception? e = null;
            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    e = ((delegate*<ExceptionIDs, Exception>)pGetRuntimeExceptionFunction)(id);
                }
            }
            catch when (true)
            {
                // disallow all exceptions leaking out of callbacks
            }
#else
            Exception? e = id switch
            {
#if !TARGET_WASMARCH
                ExceptionIDs.AccessViolation => new AccessViolationException(),
#endif
                ExceptionIDs.AmbiguousImplementation => new AmbiguousImplementationException(),
                ExceptionIDs.ArrayTypeMismatch => new ArrayTypeMismatchException(),
#if !TARGET_WASMARCH
                ExceptionIDs.DataMisaligned => new DataMisalignedException(),
                ExceptionIDs.DivideByZero => new DivideByZeroException(),
#endif
                ExceptionIDs.EntrypointNotFound => new EntryPointNotFoundException(),
                ExceptionIDs.IndexOutOfRange => new IndexOutOfRangeException(),
                ExceptionIDs.InvalidCast => new InvalidCastException(),
                ExceptionIDs.NullReference => new NullReferenceException(),
                ExceptionIDs.OutOfMemory => new OutOfMemoryException(),
#if !TARGET_WASMARCH
                ExceptionIDs.Overflow => new OverflowException(),
#pragma warning disable CS0618 // ExecutionEngineException is obsolete
                ExceptionIDs.IllegalInstruction => new ExecutionEngineException("Illegal instruction: Attempted to execute an instruction code not defined by the processor."),
                ExceptionIDs.PrivilegedInstruction => new ExecutionEngineException("Privileged instruction: Attempted to execute an instruction code that cannot be executed in user mode."),
                ExceptionIDs.InPageError => new ExecutionEngineException("In page error: Attempted to access a memory page that is not present, and the system is unable to load the page. For example, this exception might occur if a network connection is lost while running a program over a network."),
#pragma warning restore CS0618
#endif
                _ => null
            };
#endif
            // If the helper fails to yield an object, then we fail-fast.
            if (e == null)
            {
                FailFastViaClasslib(RhFailFastReason.InternalError, null, address);
            }

            return e;
        }
#if NATIVEAOT
        // Given an ExceptionID and an MethodTable address, get an exception object of a type that the module containing
        // the given address will understand. This finds the classlib-defined GetRuntimeException function and asks
        // it for the exception object.
        internal static unsafe Exception GetClasslibExceptionFromEEType(ExceptionIDs id, MethodTable* pEEType)
        {
            // Find the classlib function that will give us the exception object we want to throw. This
            // is a RuntimeExport function from the classlib module, and is therefore managed-callable.
            IntPtr pGetRuntimeExceptionFunction = IntPtr.Zero;
            if (pEEType != null)
            {
                // SAFETY: To be audited
                unsafe
                {
                    pGetRuntimeExceptionFunction = (IntPtr)InternalCalls.RhpGetClasslibFunctionFromEEType(pEEType, ClassLibFunctionId.GetRuntimeException);
                }
            }

            // Return the exception object we get from the classlib.
            Exception? e = null;
            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    e = ((delegate*<ExceptionIDs, Exception>)pGetRuntimeExceptionFunction)(id);
                }
            }
            catch when (true)
            {
                // disallow all exceptions leaking out of callbacks
            }

            // If the helper fails to yield an object, then we fail-fast.
            if (e == null)
            {
                FailFastViaClasslib(RhFailFastReason.InternalError, null, (IntPtr)pEEType);
            }

            return e;
        }

        // RhExceptionHandling_ functions are used to throw exceptions out of our asm helpers. We tail-call from
        // the asm helpers to these functions, which performs the throw. The tail-call is important: it ensures that
        // the stack is crawlable from within these functions.
        [StackTraceHidden]
        [DebuggerHidden]
        [RuntimeExport("RhExceptionHandling_FailedAllocation")]
        public static unsafe void FailedAllocation(MethodTable* pEEType, bool fIsOverflow)
        {
            ExceptionIDs exID = fIsOverflow ? ExceptionIDs.Overflow : ExceptionIDs.OutOfMemory;

            // Throw the out of memory exception defined by the classlib, using the input MethodTable*
            // to find the correct classlib.

            // SAFETY: To be audited
            unsafe
            {
                throw pEEType->GetClasslibException(exID);
            }
        }

#if !INPLACE_RUNTIME
        private static readonly OutOfMemoryException s_theOOMException = new OutOfMemoryException();

        // MRT exports GetRuntimeException for the few cases where we have a helper that throws an exception
        // and may be called by either MRT or other classlibs and that helper needs to throw an exception.
        // There are only a few cases where this happens now (the fast allocation helpers), so we limit the
        // exception types that MRT will return.
        [RuntimeExport("GetRuntimeException")]
        public static Exception GetRuntimeException(ExceptionIDs id)
        {
            switch (id)
            {
                case ExceptionIDs.OutOfMemory:
                    // Throw a preallocated exception to avoid infinite recursion.
                    return s_theOOMException;

                case ExceptionIDs.Overflow:
                    return new OverflowException();

                case ExceptionIDs.InvalidCast:
                    return new InvalidCastException();

                default:
                    Debug.Fail("unexpected ExceptionID");
                    FallbackFailFast(RhFailFastReason.InternalError, null);
                    return null;
            }
        }
#endif
#endif // NATIVEAOT

#if !TARGET_WASMARCH
        private enum HwExceptionCode : uint
        {
            STATUS_NATIVEAOT_NULL_REFERENCE = 0x00000000u,
            STATUS_NATIVEAOT_UNMANAGED_HELPER_NULL_REFERENCE = 0x00000042u,

            STATUS_DATATYPE_MISALIGNMENT = 0x80000002u,
            STATUS_ACCESS_VIOLATION = 0xC0000005u,
            STATUS_IN_PAGE_ERROR = 0xC0000006u,
            STATUS_ILLEGAL_INSTRUCTION = 0xC000001Du,
            STATUS_INTEGER_DIVIDE_BY_ZERO = 0xC0000094u,
            STATUS_INTEGER_OVERFLOW = 0xC0000095u,
            STATUS_PRIVILEGED_INSTRUCTION = 0xC0000096u,
        }
#endif
        [StructLayout(LayoutKind.Explicit, Size = AsmOffsets.SIZEOF__PAL_LIMITED_CONTEXT)]
        public struct PAL_LIMITED_CONTEXT
        {
            [FieldOffset(AsmOffsets.OFFSETOF__PAL_LIMITED_CONTEXT__IP)]
            internal unsafe IntPtr IP;
#if !NATIVEAOT
            [FieldOffset(AsmOffsets.OFFSETOF__PAL_LIMITED_CONTEXT__FP)]
            internal unsafe UIntPtr FP;
#endif
            // the rest of the struct is left unspecified.
        }

        // N.B. -- These values are burned into the throw helper assembly code and are also known to the
        //         StackFrameIterator code.
        [Flags]
        internal enum ExKind : byte
        {
            None = 0,
            Throw = 1,
            HardwareFault = 2,
            KindMask = 3,

            RethrowFlag = 4,

            SupersededFlag = 8,

            InstructionFaultFlag = 0x10
        }

        [StructLayout(LayoutKind.Explicit)]
        public ref struct ExInfo
        {
            internal void Init(object exceptionObj, bool instructionFault = false)
            {
                // _pPrevExInfo    -- set by asm helper
                // _pExContext     -- set by asm helper
                // _passNumber     -- set by asm helper
                // _kind           -- set by asm helper
                // _idxCurClause   -- set by asm helper
                // _frameIter      -- initialized explicitly during dispatch

                // SAFETY: To be audited
                unsafe
                {
                    _exception = exceptionObj;
                    if (instructionFault)
                        _kind |= ExKind.InstructionFaultFlag;
                    _notifyDebuggerSP = UIntPtr.Zero;
                }
            }

            internal void Init(object exceptionObj, ref ExInfo rethrownExInfo)
            {
                // _pPrevExInfo    -- set by asm helper
                // _pExContext     -- set by asm helper
                // _passNumber     -- set by asm helper
                // _idxCurClause   -- set by asm helper
                // _frameIter      -- initialized explicitly during dispatch

                // SAFETY: To be audited
                unsafe
                {
                    _exception = exceptionObj;
                    _kind = rethrownExInfo._kind | ExKind.RethrowFlag;
                    _notifyDebuggerSP = UIntPtr.Zero;
                }
            }

            internal object ThrownException
            {
                get
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return _exception;
                    }
                }
            }

            [FieldOffset(AsmOffsets.OFFSETOF__ExInfo__m_pPrevExInfo)]
            internal unsafe void* _pPrevExInfo;

            [FieldOffset(AsmOffsets.OFFSETOF__ExInfo__m_pExContext)]
            internal unsafe PAL_LIMITED_CONTEXT* _pExContext;

            [FieldOffset(AsmOffsets.OFFSETOF__ExInfo__m_exception)]
            private unsafe object _exception;  // actual object reference, specially reported by GcScanRootsWorker

            [FieldOffset(AsmOffsets.OFFSETOF__ExInfo__m_kind)]
            internal unsafe ExKind _kind;

            [FieldOffset(AsmOffsets.OFFSETOF__ExInfo__m_passNumber)]
            internal unsafe byte _passNumber;

            // BEWARE: This field is used by the stackwalker to know if the dispatch code has reached the
            //         point at which a handler is called.  In other words, it serves as an "is a handler
            //         active" state where '_idxCurClause == MaxTryRegionIdx' means 'no'.
            [FieldOffset(AsmOffsets.OFFSETOF__ExInfo__m_idxCurClause)]
            internal unsafe uint _idxCurClause;

            [FieldOffset(AsmOffsets.OFFSETOF__ExInfo__m_frameIter)]
            internal unsafe StackFrameIterator _frameIter;

            [FieldOffset(AsmOffsets.OFFSETOF__ExInfo__m_notifyDebuggerSP)]
            internal volatile unsafe UIntPtr _notifyDebuggerSP;
#if !NATIVEAOT
            [FieldOffset(AsmOffsets.OFFSETOF__ExInfo__m_pCatchHandler)]
            internal volatile unsafe byte* _pCatchHandler;

            [FieldOffset(AsmOffsets.OFFSETOF__ExInfo__m_handlingFrameSP)]
            internal volatile unsafe UIntPtr _handlingFrameSP;

#if TARGET_ARM64
            // On ARM64, two frames can have the same SP, when a leaf function
            // doesn't use any stack. So to distinguish between the caller frame
            // and the leaf one, we also need to know the PC of the handling frame.
            [FieldOffset(AsmOffsets.OFFSETOF__ExInfo__m_handlingFramePC)]
            internal volatile unsafe byte* _handlingFramePC;
#endif

#if TARGET_UNIX
            [FieldOffset(AsmOffsets.OFFSETOF__ExInfo__m_pReversePInvokePropagationCallback)]
            internal volatile unsafe IntPtr _pReversePInvokePropagationCallback;

            [FieldOffset(AsmOffsets.OFFSETOF__ExInfo__m_pReversePInvokePropagationContext)]
            internal volatile unsafe IntPtr _pReversePInvokePropagationContext;
#endif // TARGET_UNIX

#endif // !NATIVEAOT
        }

        // Returns the exception that is currently in flight on the current thread, including one being handled
        // by a catch handler, or null if there is no exception in flight.
        internal static unsafe object? GetCurrentException(ExInfo* pExInfo)
        {
            // SAFETY: To be audited
            unsafe
            {
                return pExInfo != null ? pExInfo->ThrownException : null;
            }
        }

#if !TARGET_WASMARCH
        //
        // Called by RhpThrowHwEx
        //
        [StackTraceHidden]
        [DebuggerHidden]
#if NATIVEAOT
        [RuntimeExport("RhThrowHwEx")]
        public static void RhThrowHwEx(uint exceptionCode, ref ExInfo exInfo)
#else
        [UnmanagedCallersOnly]
        internal static unsafe void RhThrowHwEx(uint exceptionCode, ExInfo* pExInfo)
#endif
        {
#if !NATIVEAOT
            ref ExInfo exInfo = ref /* SAFETY: To be audited */ unsafe(*pExInfo);
#endif
#if NATIVEAOT
            // SAFETY: To be audited
            unsafe
            {
                InternalCalls.RhpValidateExInfoStack();
            }
#endif
            IntPtr faultingCodeAddress;
            // SAFETY: To be audited
            unsafe
            {
                faultingCodeAddress = exInfo._pExContext->IP;
            }
            bool instructionFault = true;
            ExceptionIDs exceptionId = default(ExceptionIDs);
            Exception? exceptionToThrow = null;

            switch (exceptionCode)
            {
                case (uint)HwExceptionCode.STATUS_NATIVEAOT_NULL_REFERENCE:
                    exceptionId = ExceptionIDs.NullReference;
                    break;

                case (uint)HwExceptionCode.STATUS_NATIVEAOT_UNMANAGED_HELPER_NULL_REFERENCE:
                    // The write barrier where the actual fault happened has been unwound already.
                    // The IP of this fault needs to be treated as return address, not as IP of
                    // faulting instruction.
                    instructionFault = false;
                    exceptionId = ExceptionIDs.NullReference;
                    break;

                case (uint)HwExceptionCode.STATUS_DATATYPE_MISALIGNMENT:
                    exceptionId = ExceptionIDs.DataMisaligned;
                    break;

                // N.B. -- AVs that have a read/write address lower than 64k are already transformed to
                //         HwExceptionCode.STATUS_NATIVEAOT_NULL_REFERENCE prior to calling this routine.
                case (uint)HwExceptionCode.STATUS_ACCESS_VIOLATION:
                    exceptionId = ExceptionIDs.AccessViolation;
                    break;

                case (uint)HwExceptionCode.STATUS_INTEGER_DIVIDE_BY_ZERO:
                    exceptionId = ExceptionIDs.DivideByZero;
                    break;

                case (uint)HwExceptionCode.STATUS_INTEGER_OVERFLOW:
                    exceptionId = ExceptionIDs.Overflow;
                    break;

                case (uint)HwExceptionCode.STATUS_ILLEGAL_INSTRUCTION:
                    exceptionId = ExceptionIDs.IllegalInstruction;
                    break;

                case (uint)HwExceptionCode.STATUS_IN_PAGE_ERROR:
                    exceptionId = ExceptionIDs.InPageError;
                    break;

                case (uint)HwExceptionCode.STATUS_PRIVILEGED_INSTRUCTION:
                    exceptionId = ExceptionIDs.PrivilegedInstruction;
                    break;

                default:
                    // We don't wrap SEH exceptions from foreign code like CLR does, so we believe that we
                    // know the complete set of HW faults generated by managed code and do not need to handle
                    // this case.
                    FailFastViaClasslib(RhFailFastReason.InternalError, null, faultingCodeAddress);
                    break;
            }

            if (exceptionId != default(ExceptionIDs))
            {
                exceptionToThrow = GetClasslibException(exceptionId, faultingCodeAddress);
            }

            exInfo.Init(exceptionToThrow!, instructionFault);
            // SAFETY: To be audited
            unsafe
            {
                DispatchEx(ref exInfo._frameIter, ref exInfo);
            }
#if NATIVEAOT
            FallbackFailFast(RhFailFastReason.InternalError, null);
#endif
        }
#endif

        private const uint MaxTryRegionIdx = 0xFFFFFFFFu;

        [StackTraceHidden]
        [DebuggerHidden]
#if NATIVEAOT
        [RuntimeExport("RhThrowEx")]
        public static void RhThrowEx(object exceptionObj, ref ExInfo exInfo)
#else
        [UnmanagedCallersOnly]
        internal static unsafe void RhThrowEx(object* pExceptionObj, ExInfo* pExInfo)
#endif
        {
#if !NATIVEAOT
            object exceptionObj;
            // SAFETY: To be audited
            unsafe
            {
                exceptionObj = *pExceptionObj;
            }
            ref ExInfo exInfo = ref /* SAFETY: To be audited */ unsafe(*pExInfo);
#endif
#if NATIVEAOT

#if TARGET_WINDOWS
            // Alert the debugger that we threw an exception.
            // SAFETY: To be audited
            unsafe
            {
                InternalCalls.RhpFirstChanceExceptionNotification();
            }
#endif // TARGET_WINDOWS

            // SAFETY: To be audited
            unsafe
            {
                InternalCalls.RhpValidateExInfoStack();
            }
#endif // NATIVEAOT

            // Transform attempted throws of null to a throw of NullReferenceException.
            if (exceptionObj == null)
            {
                IntPtr faultingCodeAddress;
                // SAFETY: To be audited
                unsafe
                {
                    faultingCodeAddress = exInfo._pExContext->IP;
                }
                exceptionObj = GetClasslibException(ExceptionIDs.NullReference, faultingCodeAddress);
            }

            exInfo.Init(exceptionObj);
            // SAFETY: To be audited
            unsafe
            {
                DispatchEx(ref exInfo._frameIter, ref exInfo);
            }
#if NATIVEAOT
            FallbackFailFast(RhFailFastReason.InternalError, null);
#endif
        }

        [StackTraceHidden]
        [DebuggerHidden]
#if NATIVEAOT
        [RuntimeExport("RhRethrow")]
        public static void RhRethrow(ref ExInfo activeExInfo, ref ExInfo exInfo)
#else
        [UnmanagedCallersOnly]
        internal static unsafe void RhRethrow(ExInfo* pActiveExInfo, ExInfo* pExInfo)
#endif
        {
#if !NATIVEAOT
            ref ExInfo activeExInfo = ref /* SAFETY: To be audited */ unsafe(*pActiveExInfo);
            ref ExInfo exInfo = ref /* SAFETY: To be audited */ unsafe(*pExInfo);
#endif
#if NATIVEAOT

#if TARGET_WINDOWS
            // Alert the debugger that we threw an exception.
            // SAFETY: To be audited
            unsafe
            {
                InternalCalls.RhpFirstChanceExceptionNotification();
            }
#endif // TARGET_WINDOWS

            // SAFETY: To be audited
            unsafe
            {
                InternalCalls.RhpValidateExInfoStack();
            }
#endif // NATIVEAOT

            // We need to copy the exception object to this stack location because collided unwinds
            // will cause the original stack location to go dead.
            object rethrownException = activeExInfo.ThrownException;

            exInfo.Init(rethrownException, ref activeExInfo);
            // SAFETY: To be audited
            unsafe
            {
                DispatchEx(ref exInfo._frameIter, ref exInfo);
            }
#if NATIVEAOT
            FallbackFailFast(RhFailFastReason.InternalError, null);
#endif
        }

        [StackTraceHidden]
        [DebuggerHidden]
        private static void DispatchEx(scoped ref StackFrameIterator frameIter, ref ExInfo exInfo)
        {
            // SAFETY: To be audited
            unsafe
            {
                Debug.Assert(exInfo._passNumber == 1, "expected asm throw routine to set the pass");
            }
            object exceptionObj = exInfo.ThrownException;

            // ------------------------------------------------
            //
            // First pass
            //
            // ------------------------------------------------
            UIntPtr handlingFrameSP = MaxSP;
            byte* pCatchHandler = null;
            uint catchingTryRegionIdx = MaxTryRegionIdx;

            bool isFirstRethrowFrame;
            // SAFETY: To be audited
            unsafe
            {
                isFirstRethrowFrame = (exInfo._kind & ExKind.RethrowFlag) != 0;
            }
            bool isFirstFrame = true;
            bool isExceptionIntercepted = false;

            byte* prevControlPC = null;
            byte* prevOriginalPC = null;
            UIntPtr prevFramePtr = UIntPtr.Zero;
            bool unwoundReversePInvoke = false;
            IntPtr pReversePInvokePropagationCallback = IntPtr.Zero;
            IntPtr pReversePInvokePropagationContext = IntPtr.Zero;

            bool isValid;
            // SAFETY: To be audited
            unsafe
            {
                isValid = frameIter.Init(exInfo._pExContext, (exInfo._kind & ExKind.InstructionFaultFlag) != 0, &isExceptionIntercepted);
            }
            Debug.Assert(isValid, "RhThrowEx called with an unexpected context");

#if NATIVEAOT
            OnFirstChanceExceptionViaClassLib(exceptionObj);
#endif
            uint startIdx = MaxTryRegionIdx;
            // SAFETY: To be audited
            unsafe
            {
                for (; isValid; isValid = frameIter.Next(&startIdx, &unwoundReversePInvoke, &isExceptionIntercepted))
                {
                    // For GC stackwalking, we'll happily walk across native code blocks, but for EH dispatch, we
                    // disallow dispatching exceptions across native code.
                    if (unwoundReversePInvoke)
                        break;

                    if (isExceptionIntercepted)
                    {
                        break;
                    }

                    prevControlPC = frameIter.ControlPC;
                    prevOriginalPC = frameIter.OriginalControlPC;

                    DebugScanCallFrame(exInfo._passNumber, frameIter.ControlPC, frameIter.SP);

#if !NATIVEAOT
                    // Don't add frames at collided unwind
                    if (startIdx == MaxTryRegionIdx)
#endif
                    {
                        UpdateStackTrace(exceptionObj, exInfo._frameIter.FramePointer, (IntPtr)frameIter.OriginalControlPC, frameIter.SP, ref isFirstRethrowFrame, ref prevFramePtr, ref isFirstFrame, ref exInfo);
                    }

                    byte* pHandler;
                    if (FindFirstPassHandler(exceptionObj, startIdx, ref frameIter,
                                             out catchingTryRegionIdx, out pHandler))
                    {
                        handlingFrameSP = frameIter.SP;
                        pCatchHandler = pHandler;

                        DebugVerifyHandlingFrame(handlingFrameSP);
                        break;
                    }
                }
            }

            if (unwoundReversePInvoke)
            {
#if NATIVEAOT
#if FEATURE_OBJCMARSHAL
                // We did not find any managed handlers before hitting a reverse P/Invoke boundary.
                // See if the classlib has a handler to propagate the exception to native code.
                IntPtr pGetHandlerClasslibFunction;
                // SAFETY: To be audited
                unsafe
                {
                    pGetHandlerClasslibFunction = (IntPtr)InternalCalls.RhpGetClasslibFunctionFromCodeAddress((IntPtr)prevControlPC,
                        ClassLibFunctionId.ObjectiveCMarshalGetUnhandledExceptionPropagationHandler);
                }
                if (pGetHandlerClasslibFunction != IntPtr.Zero)
                {
                    var pGetHandler = (delegate*<object, IntPtr, out IntPtr, IntPtr>)pGetHandlerClasslibFunction;
                    // SAFETY: To be audited
                    unsafe
                    {
                        pReversePInvokePropagationCallback = pGetHandler(
                            exceptionObj, (IntPtr)prevControlPC, out pReversePInvokePropagationContext);
                    }
                    if (pReversePInvokePropagationCallback != IntPtr.Zero)
                    {
                        // Tell the second pass to unwind to this frame.
                        handlingFrameSP = frameIter.SP;
                        catchingTryRegionIdx = MaxTryRegionIdx;
                    }
                }
#endif // FEATURE_OBJCMARSHAL
#else // !NATIVEAOT
                handlingFrameSP = frameIter.SP;
                catchingTryRegionIdx = MaxTryRegionIdx;
#endif // !NATIVEAOT
            }

            if (pCatchHandler == null && pReversePInvokePropagationCallback == IntPtr.Zero && !isExceptionIntercepted
#if !NATIVEAOT
                && !unwoundReversePInvoke
#endif
            )
            {
                OnUnhandledExceptionViaClassLib(exceptionObj);

                UnhandledExceptionFailFastViaClasslib(
                    RhFailFastReason.UnhandledException,
                    exceptionObj,
                    (IntPtr)prevOriginalPC, // IP of the last frame that did not handle the exception
                    ref exInfo);
            }

            // We FailFast above if the exception goes unhandled.  Therefore, we cannot run the second pass
            // without a catch handler or propagation callback.
            Debug.Assert(pCatchHandler != null || pReversePInvokePropagationCallback != IntPtr.Zero || unwoundReversePInvoke || isExceptionIntercepted, "We should have a handler if we're starting the second pass");
            Debug.Assert(!isExceptionIntercepted || (pCatchHandler == null), "No catch handler should be returned for intercepted exceptions in the first pass");

#if !NATIVEAOT
            // SAFETY: To be audited
            unsafe
            {
                exInfo._pCatchHandler = pCatchHandler;
                exInfo._handlingFrameSP = handlingFrameSP;
#if TARGET_ARM64
                exInfo._handlingFramePC = prevOriginalPC;
#endif
#if TARGET_UNIX
                exInfo._pReversePInvokePropagationCallback = pReversePInvokePropagationCallback;
                exInfo._pReversePInvokePropagationContext = pReversePInvokePropagationContext;
#endif // TARGET_UNIX
                exInfo._idxCurClause = catchingTryRegionIdx;
            }

            return;

#else // !NATIVEAOT
            // ------------------------------------------------
            //
            // Second pass
            //
            // ------------------------------------------------

            // Due to the stackwalker logic, we cannot tolerate triggering a GC from the dispatch code once we
            // are in the 2nd pass.  This is because the stackwalker applies a particular unwind semantic to
            // 'collapse' funclets which gets confused when we walk out of the dispatch code and encounter the
            // 'main body' without first encountering the funclet.  The thunks used to invoke 2nd-pass
            // funclets will always toggle this mode off before invoking them.

            // SAFETY: To be audited
            unsafe
            {
                InternalCalls.RhpSetThreadDoNotTriggerGC();


                exInfo._passNumber = 2;
                exInfo._idxCurClause = catchingTryRegionIdx;
                startIdx = MaxTryRegionIdx;
                unwoundReversePInvoke = false;
                isExceptionIntercepted = false;
                isValid = frameIter.Init(exInfo._pExContext, (exInfo._kind & ExKind.InstructionFaultFlag) != 0, &isExceptionIntercepted);
                for (; isValid && ((byte*)frameIter.SP <= (byte*)handlingFrameSP); isValid = frameIter.Next(&startIdx, &unwoundReversePInvoke, &isExceptionIntercepted))
                {
                    Debug.Assert(isValid, "second-pass EH unwind failed unexpectedly");
                    DebugScanCallFrame(exInfo._passNumber, frameIter.ControlPC, frameIter.SP);

                    if (isExceptionIntercepted)
                    {
                        pCatchHandler = null;
                        break;
                    }

                    if (unwoundReversePInvoke)
                    {
                        Debug.Assert(pReversePInvokePropagationCallback != IntPtr.Zero, "Unwound to a reverse P/Invoke in the second pass. We should have a propagation handler.");
                        Debug.Assert(frameIter.PreviousTransitionFrame != IntPtr.Zero, "Should have a transition frame for reverse P/Invoke.");
                        Debug.Assert(frameIter.SP == handlingFrameSP, "Encountered a different reverse P/Invoke frame in the second pass.");
                        // Found the native frame that called the reverse P/invoke.
                        // It is not possible to run managed second pass handlers on a native frame.
                        break;
                    }

                    if ((frameIter.SP == handlingFrameSP)
#if TARGET_ARM64
                        && (frameIter.ControlPC == prevControlPC)
#endif
                        )
                    {
                        // invoke only a partial second-pass here...
                        InvokeSecondPass(ref exInfo, startIdx, catchingTryRegionIdx);
                        break;
                    }

                    InvokeSecondPass(ref exInfo, startIdx);
                }
            }

#if FEATURE_OBJCMARSHAL
            if (pReversePInvokePropagationCallback != IntPtr.Zero)
            {
                // SAFETY: To be audited
                unsafe
                {
                    InternalCalls.RhpPopExInfo(ref exInfo, frameIter.SP);
                    InternalCalls.RhpCallPropagateExceptionCallback(
                        pReversePInvokePropagationContext, pReversePInvokePropagationCallback, frameIter.RegisterSet, frameIter.PreviousTransitionFrame);
                }
                // the helper should jump to propagation handler and not return
                Debug.Fail("unreachable");
                FallbackFailFast(RhFailFastReason.InternalError, null);
            }
#endif // FEATURE_OBJCMARSHAL

            // ------------------------------------------------
            //
            // Call the handler and resume execution
            //
            // ------------------------------------------------
            // SAFETY: To be audited
            unsafe
            {
                exInfo._idxCurClause = catchingTryRegionIdx;
            }
            UIntPtr funcletCallerSP;
            // SAFETY: To be audited
            unsafe
            {
                byte* pResumeIP = InternalCalls.CallEHFunclet(
                    exceptionObj, pCatchHandler, frameIter.RegisterSet, &funcletCallerSP);
                InternalCalls.RhpPopExInfo(ref exInfo, frameIter.SP);
                InternalCalls.RhpResumeAfterCatch(frameIter.RegisterSet, pResumeIP);
            }
            Debug.Fail("unreachable");
            FallbackFailFast(RhFailFastReason.InternalError, null);
#endif // !NATIVEAOT
        }

        [System.Diagnostics.Conditional("DEBUG")]
        private static unsafe void DebugScanCallFrame(int passNumber, byte* ip, UIntPtr sp)
        {
            Debug.Assert(ip != null, "IP address must not be null");
        }

        [System.Diagnostics.Conditional("DEBUG")]
        private static void DebugVerifyHandlingFrame(UIntPtr handlingFrameSP)
        {
            Debug.Assert(handlingFrameSP != MaxSP, "Handling frame must have an SP value");
#if !FEATURE_INTERPRETER
            Debug.Assert(((UIntPtr*)handlingFrameSP) > &handlingFrameSP,
                "Handling frame must have a valid stack frame pointer");
#endif
        }

        // Caclulate the code offset from the start of the method as if the hot and cold regions were
        // stored sequentially in memory.
        private static unsafe uint CalculateCodeOffset(byte* pbControlPC, in MethodRegionInfo methodRegionInfo)
        {
            uint codeOffset;
            // SAFETY: To be audited
            unsafe
            {
                codeOffset = (uint)(pbControlPC - methodRegionInfo._hotStartAddress);
            }
            // If the PC is in the cold region, adjust the offset to be relative to the start of the method.
            if ((methodRegionInfo._coldSize != 0) && (codeOffset >= methodRegionInfo._hotSize))
            {
                // SAFETY: To be audited
                unsafe
                {
                    codeOffset = (uint)(methodRegionInfo._hotSize + (nuint)(pbControlPC - methodRegionInfo._coldStartAddress));
                }
            }

            return codeOffset;
        }

        [StackTraceHidden]
        [DebuggerHidden]
        private static void UpdateStackTrace(object exceptionObj, UIntPtr curFramePtr, IntPtr ip, UIntPtr sp,
            ref bool isFirstRethrowFrame, ref UIntPtr prevFramePtr, ref bool isFirstFrame, ref ExInfo exInfo)
        {
            // We use the fact that all funclet stack frames belonging to the same logical method activation
            // will have the same FramePointer value.  Additionally, the stackwalker will return a sequence of
            // callbacks for all the funclet stack frames, one right after the other.  The classlib doesn't
            // want to know about funclets, so we strip them out by only reporting the first frame of a
            // sequence of funclets.  This is correct because the leafmost funclet is first in the sequence
            // and corresponds to the current 'IP state' of the method.
#if NATIVEAOT
            if ((prevFramePtr == UIntPtr.Zero) || (curFramePtr != prevFramePtr))
#endif
            {
                AppendExceptionStackFrameViaClasslib(exceptionObj, ip, sp, ref exInfo,
                    ref isFirstRethrowFrame, ref isFirstFrame);
            }
            prevFramePtr = curFramePtr;
        }

        [StackTraceHidden]
        [DebuggerHidden]
        private static unsafe bool FindFirstPassHandler(object exception, uint idxStart,
            ref StackFrameIterator frameIter, out uint tryRegionIdx, out byte* pHandler)
        {
            pHandler = null;
            tryRegionIdx = MaxTryRegionIdx;

            EHEnum ehEnum;
            MethodRegionInfo methodRegionInfo;
            // SAFETY: To be audited
            unsafe
            {
                if (!InternalCalls.RhpEHEnumInitFromStackFrameIterator(ref frameIter, out methodRegionInfo, &ehEnum))
                    return false;
            }


            uint codeOffset;
            // SAFETY: To be audited
            unsafe
            {
                byte* pbControlPC = frameIter.ControlPC;
                codeOffset = CalculateCodeOffset(pbControlPC, in methodRegionInfo);
            }

            uint lastTryStart = 0, lastTryEnd = 0;

            // Search the clauses for one that contains the current offset.
            RhEHClause ehClause;
            // SAFETY: To be audited
            unsafe
            {
                for (uint curIdx = 0; InternalCalls.RhpEHEnumNext(&ehEnum, &ehClause); curIdx++)
                {
                    //
                    // Skip to the starting try region.  This is used by collided unwinds and rethrows to pickup where
                    // the previous dispatch left off.
                    //
                    if (idxStart != MaxTryRegionIdx)
                    {
                        if (curIdx <= idxStart)
                        {
                            lastTryStart = ehClause._tryStartOffset; lastTryEnd = ehClause._tryEndOffset;
                            continue;
                        }

                        // Now, we continue skipping while the try region is identical to the one that invoked the
                        // previous dispatch.
                        if ((ehClause._tryStartOffset == lastTryStart) && (ehClause._tryEndOffset == lastTryEnd)
#if !NATIVEAOT
                            && (ehClause._isSameTry)
#endif
                        )
                            continue;

                        // We are done skipping. This is required to handle empty finally block markers that are used
                        // to separate runs of different try blocks with same native code offsets.
                        idxStart = MaxTryRegionIdx;
                    }

                    RhEHClauseKind clauseKind = ehClause._clauseKind;

                    if (((clauseKind != RhEHClauseKind.RH_EH_CLAUSE_TYPED) &&
                         (clauseKind != RhEHClauseKind.RH_EH_CLAUSE_FILTER))
                        || !ehClause.ContainsCodeOffset(codeOffset))
                    {
                        continue;
                    }

                    // Found a containing clause. Because of the order of the clauses, we know this is the
                    // most containing.
                    if (clauseKind == RhEHClauseKind.RH_EH_CLAUSE_TYPED)
                    {
                        if (ShouldTypedClauseCatchThisException(exception, (MethodTable*)ehClause._pTargetType, !frameIter.IsRuntimeWrappedExceptions))
                        {
                            pHandler = ehClause._handlerAddress;
                            tryRegionIdx = curIdx;
                            return true;
                        }
                    }
                    else
                    {
                        byte* pFilterFunclet = ehClause._filterAddress;

                        bool shouldInvokeHandler = false;
#if NATIVEAOT
                        try
                        {
                            UIntPtr funcletCallerSP;
                            shouldInvokeHandler =
                                InternalCalls.CallEHFilterFunclet(exception, frameIter.RegisterSet, pFilterFunclet, &funcletCallerSP) != 0;
                        }
                        catch when (true)
                        {
                            // Prevent leaking any exception from the filter funclet
                        }
#else // NATIVEAOT
                        shouldInvokeHandler =
                            InternalCalls.RhpCallFilterFunclet(ObjectHandleOnStack.Create(ref exception), pFilterFunclet, frameIter.RegisterSet);
#endif // NATIVEAOT

                        if (shouldInvokeHandler)
                        {
                            pHandler = ehClause._handlerAddress;
                            tryRegionIdx = curIdx;
                            return true;
                        }
                    }
                }
            }

            return false;
        }

#if DEBUG && !INPLACE_RUNTIME && NATIVEAOT
        private static MethodTable* s_pLowLevelObjectType;
        private static void AssertNotRuntimeObject(MethodTable* pClauseType)
        {
            //
            // The C# try { } catch { } clause expands into a typed catch of System.Object.
            // Since runtime has its own definition of System.Object, try { } catch { } might not do what
            // was intended (catch all exceptions).
            //
            // This assertion is making sure we don't use try { } catch { } within the runtime.
            // The runtime codebase should either use try { } catch (Exception) { } for exception types
            // from the runtime or a try { } catch when (true) { } to catch all exceptions.
            //

            if (s_pLowLevelObjectType == null)
            {
                // Allocating might fail, but since this is just a debug assert, it's probably fine.
                s_pLowLevelObjectType = new System.Object().MethodTable;
            }

            Debug.Assert(!pClauseType->IsEquivalentTo(s_pLowLevelObjectType));
        }
#endif // DEBUG && !INPLACE_RUNTIME && NATIVEAOT


        private static unsafe bool ShouldTypedClauseCatchThisException(object exception, MethodTable* pClauseType, bool tryUnwrapException)
        {
#if NATIVEAOT
#if DEBUG && !INPLACE_RUNTIME
            AssertNotRuntimeObject(pClauseType);
#endif

            // SAFETY: To be audited
            unsafe
            {
                return TypeCast.IsInstanceOfException(pClauseType, exception);
            }
#else
            if (tryUnwrapException && exception is RuntimeWrappedException ex)
            {
                exception = ex.WrappedException;
            }

            MethodTable* mt;
            // SAFETY: To be audited
            unsafe
            {
                mt = RuntimeHelpers.GetMethodTable(exception);
            }
            while (mt != null)
            {
                if (pClauseType == mt)
                {
                    return true;
                }

                // SAFETY: To be audited
                unsafe
                {
                    mt = mt->ParentMethodTable;
                }
            }

            return false;
#endif
        }

#if NATIVEAOT
        private static void InvokeSecondPass(ref ExInfo exInfo, uint idxStart)
        {
            InvokeSecondPass(ref exInfo, idxStart, MaxTryRegionIdx);
        }

        private static void InvokeSecondPass(ref ExInfo exInfo, uint idxStart, uint idxLimit)
        {
            EHEnum ehEnum;
            MethodRegionInfo methodRegionInfo;

            // SAFETY: To be audited
            unsafe
            {
                if (!InternalCalls.RhpEHEnumInitFromStackFrameIterator(ref exInfo._frameIter, out methodRegionInfo, &ehEnum))
                    return;
            }


            uint codeOffset;
            // SAFETY: To be audited
            unsafe
            {
                byte* pbControlPC = exInfo._frameIter.ControlPC;
                codeOffset = CalculateCodeOffset(pbControlPC, in methodRegionInfo);
            }

            uint lastTryStart = 0, lastTryEnd = 0;

            // Search the clauses for one that contains the current offset.
            RhEHClause ehClause;
            // SAFETY: To be audited
            unsafe
            {
                for (uint curIdx = 0; InternalCalls.RhpEHEnumNext(&ehEnum, &ehClause) && curIdx < idxLimit; curIdx++)
                {
                    //
                    // Skip to the starting try region.  This is used by collided unwinds and rethrows to pickup where
                    // the previous dispatch left off.
                    //
                    if (idxStart != MaxTryRegionIdx)
                    {
                        if (curIdx <= idxStart)
                        {
                            lastTryStart = ehClause._tryStartOffset; lastTryEnd = ehClause._tryEndOffset;
                            continue;
                        }

                        // Now, we continue skipping while the try region is identical to the one that invoked the
                        // previous dispatch.
                        if ((ehClause._tryStartOffset == lastTryStart) && (ehClause._tryEndOffset == lastTryEnd))
                            continue;

                        // We are done skipping. This is required to handle empty finally block markers that are used
                        // to separate runs of different try blocks with same native code offsets.
                        idxStart = MaxTryRegionIdx;
                    }

                    RhEHClauseKind clauseKind = ehClause._clauseKind;

                    if ((clauseKind != RhEHClauseKind.RH_EH_CLAUSE_FAULT)
                        || !ehClause.ContainsCodeOffset(codeOffset))
                    {
                        continue;
                    }

                    // Found a containing clause. Because of the order of the clauses, we know this is the
                    // most containing.

                    // N.B. -- We need to suppress GC "in-between" calls to finallys in this loop because we do
                    // not have the correct next-execution point live on the stack and, therefore, may cause a GC
                    // hole if we allow a GC between invocation of finally funclets (i.e. after one has returned
                    // here to the dispatcher, but before the next one is invoked).  Once they are running, it's
                    // fine for them to trigger a GC, obviously.
                    //
                    // As a result, the funclet call helper will set this state in the runtime upon return from the
                    // funclet, and we need to reset it if/when we fall out of the loop and we know that the
                    // method will no longer get any more GC callbacks.

                    byte* pFinallyHandler = ehClause._handlerAddress;
                    exInfo._idxCurClause = curIdx;
                    UIntPtr funcletCallerSP;
                    InternalCalls.CallEHFunclet(null, pFinallyHandler, exInfo._frameIter.RegisterSet, &funcletCallerSP);
                    exInfo._idxCurClause = MaxTryRegionIdx;
                }
            }
        }

#pragma warning disable IDE0060
        [UnmanagedCallersOnly(EntryPoint = "RhpFailFastForPInvokeExceptionPreemp")]
        public static unsafe void RhpFailFastForPInvokeExceptionPreemp(IntPtr PInvokeCallsiteReturnAddr, void* pExceptionRecord, void* pContextRecord)
        {
            FailFastViaClasslib(RhFailFastReason.UnhandledExceptionFromPInvoke, null, PInvokeCallsiteReturnAddr);
        }
        [RuntimeExport("RhpFailFastForPInvokeExceptionCoop")]
        public static unsafe void RhpFailFastForPInvokeExceptionCoop(IntPtr classlibBreadcrumb, void* pExceptionRecord, void* pContextRecord)
        {
            FailFastViaClasslib(RhFailFastReason.UnhandledExceptionFromPInvoke, null, classlibBreadcrumb);
        }
#pragma warning restore IDE0060
#endif
    } // static class EH
}
