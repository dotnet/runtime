// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include <unixasmmacros.inc>
#include "AsmOffsets.inc"

//
// The prolog for all GC suspension hijacks (normal and stress). Fixes up the hijacked return address, and
// clears the hijack state.
//
// Register state on entry:
//  All registers correct for return to the original return address.
//
// Register state on exit:
//  a4: thread pointer
//  a0, a1, a2: preserved
//
.macro FixupHijackedCallstack

    // a4 <- GetThread()
    INLINE_GETTHREAD  $a4

    //
    // Fix the stack by restoring the original return address
    //
    ld.d  $ra, $a4, OFFSETOF__Thread__m_pvHijackedReturnAddress

    //
    // Clear hijack state
    //
    st.d  $zero, $a4, OFFSETOF__Thread__m_ppvHijackedReturnAddressLocation
    st.d  $zero, $a4, OFFSETOF__Thread__m_pvHijackedReturnAddress
.endm

//
// GC Probe Hijack target
//
NESTED_ENTRY RhpGcProbeHijack, _TEXT, NoHandler
    FixupHijackedCallstack

    PREPARE_EXTERNAL_VAR_INDIRECT_W RhpTrapThreads, $a3
    bstrpick.d  $t8, $a3, TrapThreadsFlags_TrapThreads_Bit, TrapThreadsFlags_TrapThreads_Bit
    bnez  $t8, LOCAL_LABEL(WaitForGC)
    jirl  $r0, $ra, 0

LOCAL_LABEL(WaitForGC):
    li.d  $t3, (DEFAULT_FRAME_SAVE_FLAGS + PTFF_SAVE_R4 + PTFF_SAVE_R5 + PTFF_SAVE_R6 + PTFF_THREAD_HIJACK)
    b  C_FUNC(RhpWaitForGC)
NESTED_END RhpGcProbeHijack

.global C_FUNC(RhpThrowHwEx)

NESTED_ENTRY RhpWaitForGC, _TEXT, NoHandler
    PUSH_PROBE_FRAME $a4, $a3, $t3
    st.d  $sp, $a4, OFFSETOF__Thread__m_pDeferredTransitionFrame

    ld.d        $a0, $a4, OFFSETOF__Thread__m_pDeferredTransitionFrame
    bl  C_FUNC(RhpWaitForGC2)

    POP_PROBE_FRAME
    EPILOG_RETURN
NESTED_END RhpWaitForGC

.global C_FUNC(RhpGcPoll2)

NESTED_ENTRY RhpGcPollRare, _TEXT, NoHandler
    PUSH_COOP_PINVOKE_FRAME  $a0
    bl  RhpGcPoll2
    POP_COOP_PINVOKE_FRAME
    jirl  $r0, $ra, 0
NESTED_END RhpGcPollRare
