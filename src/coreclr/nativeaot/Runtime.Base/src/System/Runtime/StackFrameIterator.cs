// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Runtime.InteropServices;
#if !NATIVEAOT
using System.Runtime.ExceptionServices;
#endif

namespace System.Runtime
{
    [StructLayout(LayoutKind.Explicit, Size = AsmOffsets.SIZEOF__REGDISPLAY)]
    internal struct REGDISPLAY
    {
        [FieldOffset(AsmOffsets.OFFSETOF__REGDISPLAY__SP)]
        internal unsafe UIntPtr SP;
#if !NATIVEAOT
        [FieldOffset(AsmOffsets.OFFSETOF__REGDISPLAY__ControlPC)]
        internal unsafe IntPtr ControlPC;
        [FieldOffset(AsmOffsets.OFFSETOF__REGDISPLAY__m_pCurrentContext)]
        internal unsafe EH.PAL_LIMITED_CONTEXT* m_pCurrentContext;
#endif
    }

    [StructLayout(LayoutKind.Explicit, Size = AsmOffsets.SIZEOF__StackFrameIterator)]
    internal struct StackFrameIterator
    {
#if !NATIVEAOT
        [FieldOffset(AsmOffsets.OFFSETOF__StackFrameIterator__m_pRegDisplay)]
        private unsafe REGDISPLAY* _pRegDisplay;

        [FieldOffset(AsmOffsets.OFFSETOF__StackFrameIterator__m_AdjustedControlPC)]
        internal unsafe byte* ControlPC;
        internal unsafe byte* OriginalControlPC { get { return (byte*)/* SAFETY: To be audited */ unsafe(_pRegDisplay->ControlPC); } }
        internal unsafe void* RegisterSet { get { return /* SAFETY: To be audited */ unsafe(_pRegDisplay); } }
        internal UIntPtr SP { get { return /* SAFETY: To be audited */ unsafe(_pRegDisplay->SP); } }
        internal UIntPtr FramePointer { get { return /* SAFETY: To be audited */ unsafe(_pRegDisplay->m_pCurrentContext->FP); } }
        [FieldOffset(AsmOffsets.OFFSETOF__StackFrameIterator__m_isRuntimeWrappedExceptions)]
        private unsafe byte _IsRuntimeWrappedExceptions;
        internal bool IsRuntimeWrappedExceptions { get { return /* SAFETY: To be audited */ unsafe(_IsRuntimeWrappedExceptions) != 0; } }
#else // NATIVEAOT
        [FieldOffset(AsmOffsets.OFFSETOF__StackFrameIterator__m_FramePointer)]
        private unsafe UIntPtr _framePointer;
        [FieldOffset(AsmOffsets.OFFSETOF__StackFrameIterator__m_ControlPC)]
        private unsafe IntPtr _controlPC;
        [FieldOffset(AsmOffsets.OFFSETOF__StackFrameIterator__m_RegDisplay)]
        private unsafe REGDISPLAY _regDisplay;
        [FieldOffset(AsmOffsets.OFFSETOF__StackFrameIterator__m_OriginalControlPC)]
        private unsafe IntPtr _originalControlPC;
        [FieldOffset(AsmOffsets.OFFSETOF__StackFrameIterator__m_pPreviousTransitionFrame)]
        private unsafe IntPtr _pPreviousTransitionFrame;

        internal unsafe byte* ControlPC { get { return (byte*)/* SAFETY: To be audited */ unsafe(_controlPC); } }
        internal unsafe byte* OriginalControlPC { get { return (byte*)/* SAFETY: To be audited */ unsafe(_originalControlPC); } }
        internal unsafe void* RegisterSet
        {
            get
            {
                // SAFETY: To be audited
                unsafe
                {
                    fixed (void* pRegDisplay = &_regDisplay) { return pRegDisplay; }
                }
            }
        }
        internal UIntPtr SP { get { return /* SAFETY: To be audited */ unsafe(_regDisplay.SP); } }
        internal UIntPtr FramePointer { get { return /* SAFETY: To be audited */ unsafe(_framePointer); } }
        internal IntPtr PreviousTransitionFrame { get { return /* SAFETY: To be audited */ unsafe(_pPreviousTransitionFrame); } }
#pragma warning disable CA1822
        internal bool IsRuntimeWrappedExceptions { get { return false; } }
#pragma warning restore CA1822
#endif // NATIVEAOT

        [StackTraceHidden]
        [DebuggerHidden]
        internal unsafe bool Init(EH.PAL_LIMITED_CONTEXT* pStackwalkCtx, bool instructionFault = false, bool* fIsExceptionIntercepted = null)
        {
            // SAFETY: To be audited
            unsafe
            {
                return InternalCalls.RhpSfiInit(ref this, pStackwalkCtx, instructionFault, fIsExceptionIntercepted);
            }
        }

        [StackTraceHidden]
        [DebuggerHidden]
        internal bool Next()
        {
            // SAFETY: To be audited
            unsafe
            {
                return Next(null, null, null);
            }
        }

        [StackTraceHidden]
        [DebuggerHidden]
        internal unsafe bool Next(uint* uExCollideClauseIdx, bool* fIsExceptionIntercepted)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Next(uExCollideClauseIdx, null, fIsExceptionIntercepted);
            }
        }

        [StackTraceHidden]
        [DebuggerHidden]
        internal unsafe bool Next(uint* uExCollideClauseIdx, bool* fUnwoundReversePInvoke, bool* fIsExceptionIntercepted)
        {
            // SAFETY: To be audited
            unsafe
            {
                return InternalCalls.RhpSfiNext(ref this, uExCollideClauseIdx, fUnwoundReversePInvoke, fIsExceptionIntercepted);
            }
        }
    }
}
