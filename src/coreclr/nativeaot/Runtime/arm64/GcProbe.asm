;; Licensed to the .NET Foundation under one or more agreements.
;; The .NET Foundation licenses this file to you under the MIT license.

#include "AsmMacros.h"

    TEXTAREA

    EXTERN      RhpGcPoll2

;;
;; The prolog for all GC suspension hijacks (normal and stress). Fixes up the hijacked return address, and
;; clears the hijack state.
;;
;; Register state on entry:
;;  All registers correct for return to the original return address.
;;
;; Register state on exit:
;;  x9: thread pointer
;;  x0-x7 preserved, x10, x16 and x17 trashed
;;
    MACRO
        FixupHijackedCallstack

        ;; x9 <- GetThread(), TRASHES x10
        INLINE_GETTHREAD x9, x10

        ;;
        ;; Fix the stack by restoring and authenticating the original return address.
        ;;
        ldr         lr, [x9, #OFFSETOF__Thread__m_pvHijackedReturnAddress]
        ldr         x16, [x9, #OFFSETOF__Thread__m_pSpForPacSign]
        cbz         x16, %ft1
        ;; Code compiled with return address signing can run on hardware without pointer authentication,
        ;; where autib is undefined. autib1716 is in the hint space, so it is a NOP there.
        mov         x17, lr
        DCD         0xD50321DF  ;; autib1716 instruction in binary to avoid requiring PAC-enabled assemblers
        mov         lr, x17

1
        ;;
        ;; Clear hijack state
        ;;
        ASSERT OFFSETOF__Thread__m_pvHijackedReturnAddress == (OFFSETOF__Thread__m_ppvHijackedReturnAddressLocation + 8)
        ;; Clear m_ppvHijackedReturnAddressLocation, m_pvHijackedReturnAddress, and m_pSpForPacSign
        stp         xzr, xzr, [x9, #OFFSETOF__Thread__m_ppvHijackedReturnAddressLocation]
        str         xzr, [x9, #OFFSETOF__Thread__m_pSpForPacSign]
    MEND

    MACRO
        HijackTargetFakeProlog

        ;; This is a fake entrypoint for the method that 'tricks' the OS into calling our personality routine.
        ;; The code here should never be executed, and the unwind info is bogus, but we don't mind since the
        ;; stack is broken by the hijack anyway until after we fix it below.
        PROLOG_SAVE_REG_PAIR   fp, lr, #-0x10!
        nop                     ; We also need a nop here to simulate the implied bl instruction.  Without
                                ; this, an OS-applied -4 will back up into the method prolog and the unwind
                                ; will not be applied as desired.

    MEND

;;
;; GC Probe Hijack target
;;

    NESTED_ENTRY RhpGcProbeHijackWrapper, .text
        HijackTargetFakeProlog

    LABELED_RETURN_ADDRESS RhpGcProbeHijack
        FixupHijackedCallstack

        ldr         x10, =RhpTrapThreads
        ldr         w10, [x10]
        tbnz        x10, #TrapThreadsFlags_TrapThreads_Bit, WaitForGC
        ret

WaitForGC
        mov         x12, #(DEFAULT_FRAME_SAVE_FLAGS + PTFF_SAVE_X0 + PTFF_SAVE_X1 + PTFF_SAVE_X2 + PTFF_SAVE_X3 + PTFF_SAVE_X4 + PTFF_SAVE_X5 + PTFF_SAVE_X6 + PTFF_SAVE_X7)
        movk        x12, #PTFF_THREAD_HIJACK_HI, lsl #32
        b           RhpWaitForGC
    NESTED_END RhpGcProbeHijackWrapper

    EXTERN RhpThrowHwEx

    NESTED_ENTRY RhpWaitForGC
        PUSH_PROBE_FRAME x9, x10, x12
        mov         x10, sp
        str         x10, [x9, #OFFSETOF__Thread__m_pDeferredTransitionFrame]

        ldr         x0, [x9, #OFFSETOF__Thread__m_pDeferredTransitionFrame]
        bl          RhpWaitForGC2

        POP_PROBE_FRAME
        EPILOG_RETURN
    NESTED_END RhpWaitForGC

    NESTED_ENTRY RhpGcPollRare
        PUSH_COOP_PINVOKE_FRAME x0
        bl          RhpGcPoll2
        POP_COOP_PINVOKE_FRAME
        ret
    NESTED_END RhpGcPollRare


    end
