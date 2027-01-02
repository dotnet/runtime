// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include <unixasmmacros.inc>
#include "AsmOffsets.inc"

// Fix up the hijacked callstack
.macro FixupHijackedCallstack

    // a4 <- GetThread()
    mv  t1, a0
    INLINE_GETTHREAD a4
    mv  a0, t1

    // Fix the stack by restoring the original return address
    ld  ra, OFFSETOF__Thread__m_pvHijackedReturnAddress(a4)

    // Clear hijack state
    sd  zero, OFFSETOF__Thread__m_ppvHijackedReturnAddressLocation(a4)
    sd  zero, OFFSETOF__Thread__m_pvHijackedReturnAddress(a4)
.endm

//
// GC Probe Hijack target
//
NESTED_ENTRY RhpGcProbeHijack, _TEXT, NoHandler
    FixupHijackedCallstack

    PREPARE_EXTERNAL_VAR_INDIRECT_W RhpTrapThreads, t3
    andi  t3, t3, 1 << TrapThreadsFlags_TrapThreads_Bit
    bnez  t3, LOCAL_LABEL(WaitForGC)
    jr  ra

LOCAL_LABEL(WaitForGC):
    li  t3, (DEFAULT_FRAME_SAVE_FLAGS + PTFF_SAVE_A0 + PTFF_SAVE_A1 + PTFF_SAVE_A2 + PTFF_THREAD_HIJACK)
    tail  C_FUNC(RhpWaitForGC)
NESTED_END RhpGcProbeHijack

.global C_FUNC(RhpThrowHwEx)

// Wait for GC function
NESTED_ENTRY RhpWaitForGC, _TEXT, NoHandler
    PUSH_PROBE_FRAME a4, a3, t3
    sd  sp, OFFSETOF__Thread__m_pDeferredTransitionFrame(a4)

    ld  a0, OFFSETOF__Thread__m_pDeferredTransitionFrame(a4)
    call  C_FUNC(RhpWaitForGC2)

    POP_PROBE_FRAME
    EPILOG_RETURN
NESTED_END RhpWaitForGC

.global C_FUNC(RhpGcPoll2)

// Rare GC Poll function
NESTED_ENTRY RhpGcPollRare, _TEXT, NoHandler
    PUSH_COOP_PINVOKE_FRAME a0
    call  RhpGcPoll2
    POP_COOP_PINVOKE_FRAME
    jr  ra
NESTED_END RhpGcPollRare
