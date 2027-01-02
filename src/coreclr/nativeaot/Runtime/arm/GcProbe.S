// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

.syntax unified
.thumb

#include <unixasmmacros.inc>
#include "AsmOffsets.inc"

.global RhpGcPoll2
.global RhpThrowHwEx

//
// The prolog for all GC suspension hijacks (normal and stress). Fixes up the hijacked return address, and
// clears the hijack state.
//
// Register state on entry:
//  All registers correct for return to the original return address.
//
// Register state on exit:
//  r3: thread pointer
//  r0, r1, r2: preserved, other volatile regs trashed
//
.macro FixupHijackedCallstack
    push        {r0, r1, r2}

    // align stack to 8 bytes
    sub         sp, sp, #4

    // r0 <- GetThread()
    INLINE_GETTHREAD

    mov         r3, r0

    // restore alignment
    add         sp, sp, #4

    pop         {r0, r1, r2}

    // Fix the stack by restoring the original return address
    ldr         lr, [r3, #OFFSETOF__Thread__m_pvHijackedReturnAddress]

    // Clear hijack state
    mov         r12, #0
    str         r12, [r3, #OFFSETOF__Thread__m_ppvHijackedReturnAddressLocation]
    str         r12, [r3, #OFFSETOF__Thread__m_pvHijackedReturnAddress]
.endm

NESTED_ENTRY RhpWaitForGC, _TEXT, NoHandler
    PUSH_PROBE_FRAME r3, r2, r12
    str         sp, [r3, #OFFSETOF__Thread__m_pDeferredTransitionFrame]

    ldr         r0, [r3, #OFFSETOF__Thread__m_pDeferredTransitionFrame]
    bl          RhpWaitForGC2

    POP_PROBE_FRAME
    bx          lr

NESTED_END RhpWaitForGC

NESTED_ENTRY RhpGcPollRare, _TEXT, NoHandler
    PUSH_COOP_PINVOKE_FRAME r0
    bl RhpGcPoll2
    POP_COOP_PINVOKE_FRAME
    bx           lr
NESTED_END RhpGcPollRare

NESTED_ENTRY RhpGcProbeHijack, _TEXT, NoHandler
    FixupHijackedCallstack

    PREPARE_EXTERNAL_VAR_INDIRECT RhpTrapThreads, r12
    tst         r12, #TrapThreadsFlags_TrapThreads
    bne         LOCAL_LABEL(WaitForGC)
    bx          lr
LOCAL_LABEL(WaitForGC):
    mov         r12, #(DEFAULT_FRAME_SAVE_FLAGS + PTFF_SAVE_R0 + PTFF_SAVE_R1 + PTFF_SAVE_R2)
    orr         r12, r12, #PTFF_THREAD_HIJACK
    b           RhpWaitForGC
NESTED_END RhpGcProbeHijack
