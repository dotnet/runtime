// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include <unixasmmacros.inc>
#include "AsmOffsets.inc"

.arch_extension pauth

//
// The prolog for all GC suspension hijacks (normal and stress). Fixes up the hijacked return address, and
// clears the hijack state.
//
// Register state on entry:
//  All registers correct for return to the original return address.
//
// Register state on exit:
//  x9: thread pointer
//  x0-x7, q0-q7 preserved, x10, x16 and x17 trashed
//
.macro FixupHijackedCallstack

    // x9 <- GetThread()

#ifdef FEATURE_EMULATED_TLS
    // Save x0-x7 and q0-q7 around RhpGetThread call (it trashes all scratch registers)
    PROLOG_SAVE_REG_PAIR_INDEXED   fp, lr, -0xD0
    stp         x0, x1, [sp, #0x10]
    stp         x2, x3, [sp, #0x20]
    stp         x4, x5, [sp, #0x30]
    stp         x6, x7, [sp, #0x40]
    SAVE_FLOAT_ARGUMENT_REGISTERS sp, 0x50

    bl C_FUNC(RhpGetThread)
    mov x9, x0

    RESTORE_FLOAT_ARGUMENT_REGISTERS sp, 0x50
    ldp         x0, x1, [sp, #0x10]
    ldp         x2, x3, [sp, #0x20]
    ldp         x4, x5, [sp, #0x30]
    ldp         x6, x7, [sp, #0x40]
    EPILOG_RESTORE_REG_PAIR_INDEXED   fp, lr, 0xD0
#else
    // INLINE_GETTHREAD makes blr calls that trash volatile FP registers.
    // Save and restore q0-q7 around the call.
    sub         sp, sp, #0x80
    .cfi_adjust_cfa_offset 0x80
    SAVE_FLOAT_ARGUMENT_REGISTERS sp, 0

    INLINE_GETTHREAD x9

    RESTORE_FLOAT_ARGUMENT_REGISTERS sp, 0
    add         sp, sp, #0x80
    .cfi_adjust_cfa_offset -0x80
#endif

    //
    // Fix the stack by restoring and authenticating the original return address.
    //
    ldr         lr, [x9, #OFFSETOF__Thread__m_pvHijackedReturnAddress]
    ldr         x16, [x9, #OFFSETOF__Thread__m_pSpForPacSign]
    cbz         x16, 1f
    // Code compiled with return address signing can run on hardware without pointer authentication,
    // where autia is undefined. autia1716 is in the hint space, so it is a NOP there.
    mov         x17, lr
    autia1716
    mov         lr, x17

1:
    //
    // Clear hijack state
    //
    // Clear m_ppvHijackedReturnAddressLocation, m_pvHijackedReturnAddress, and m_pSpForPacSign
    stp         xzr, xzr, [x9, #OFFSETOF__Thread__m_ppvHijackedReturnAddressLocation]
    str         xzr, [x9, #OFFSETOF__Thread__m_pSpForPacSign]
.endm

//
// GC Probe Hijack target
//
NESTED_ENTRY RhpGcProbeHijack, _TEXT, NoHandler
    FixupHijackedCallstack

    PREPARE_EXTERNAL_VAR_INDIRECT_W RhpTrapThreads, 10
    tbnz        x10, #TrapThreadsFlags_TrapThreads_Bit, LOCAL_LABEL(WaitForGC)
    ret

LOCAL_LABEL(WaitForGC):
    mov         x12, DEFAULT_FRAME_SAVE_FLAGS + PTFF_SAVE_X0 + PTFF_SAVE_X1 + PTFF_SAVE_X2 + PTFF_SAVE_X3 + PTFF_SAVE_X4 + PTFF_SAVE_X5 + PTFF_SAVE_X6 + PTFF_SAVE_X7
    movk        x12, PTFF_THREAD_HIJACK_HI, lsl #32
    b           C_FUNC(RhpWaitForGC)
NESTED_END RhpGcProbeHijack

.global C_FUNC(RhpThrowHwEx)

NESTED_ENTRY RhpWaitForGC, _TEXT, NoHandler
    PUSH_PROBE_FRAME x9, x10, x12
    mov         x10, sp
    str         x10, [x9, #OFFSETOF__Thread__m_pDeferredTransitionFrame]

    ldr         x0, [x9, #OFFSETOF__Thread__m_pDeferredTransitionFrame]
    bl          C_FUNC(RhpWaitForGC2)

    POP_PROBE_FRAME
    EPILOG_RETURN
NESTED_END RhpWaitForGC

.global C_FUNC(RhpGcPoll2)

NESTED_ENTRY RhpGcPollRare, _TEXT, NoHandler
    PUSH_COOP_PINVOKE_FRAME x0
    bl C_FUNC(RhpGcPoll2)
    POP_COOP_PINVOKE_FRAME
    ret
NESTED_END RhpGcPollRare
