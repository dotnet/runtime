;; Licensed to the .NET Foundation under one or more agreements.
;; The .NET Foundation licenses this file to you under the MIT license.

include AsmMacros.inc

;;
;; The prolog for all GC suspension hijacks (normal and stress). Fixes up the hijacked return address, and
;; clears the hijack state.
;;
;; Register state on entry:
;;  All registers correct for return to the original return address.
;;
;; Register state on exit:
;;  R10: thread pointer
;;  RAX/RCX/RDX/R8/R9: preserved, R11 trashed
;;
FixupHijackedCallstack macro
        ;; r10 <- GetThread(), TRASHES r11
        INLINE_GETTHREAD r10, r11

        ;; Fix the stack by pushing the original return address
        mov         r11, [r10 + OFFSETOF__Thread__m_pvHijackedReturnAddress]
        push        r11

        ;; Clear hijack state
        xor         r11, r11
        mov         [r10 + OFFSETOF__Thread__m_ppvHijackedReturnAddressLocation], r11
        mov         [r10 + OFFSETOF__Thread__m_pvHijackedReturnAddress], r11
endm

;;
;; GC Probe Hijack target
;;
NESTED_ENTRY RhpGcProbeHijack, _TEXT
        END_PROLOGUE
        FixupHijackedCallstack

        test        [RhpTrapThreads], TrapThreadsFlags_TrapThreads
        jnz         @f
        ret
@@:
        mov         r11d, DEFAULT_FRAME_SAVE_FLAGS + PTFF_SAVE_RAX + PTFF_SAVE_RCX + PTFF_SAVE_RDX + PTFF_SAVE_R8 + PTFF_SAVE_R9 + PTFF_THREAD_HIJACK
        jmp         RhpWaitForGC
NESTED_END RhpGcProbeHijack, _TEXT

NESTED_ENTRY RhpWaitForGC, _TEXT
        PUSH_PROBE_FRAME r10, rax, r11
        mov         [r10 + OFFSETOF__Thread__m_pDeferredTransitionFrame], rax
        END_PROLOGUE

        mov         rbx, r10
        mov         rcx, [rbx + OFFSETOF__Thread__m_pDeferredTransitionFrame]
        call        RhpWaitForGC2

        POP_PROBE_FRAME
        ret

NESTED_END RhpWaitForGC, _TEXT

NESTED_ENTRY RhpGcPollRare, _TEXT
        PUSH_COOP_PINVOKE_FRAME rcx
        call        RhpGcPoll2
        POP_COOP_PINVOKE_FRAME
        ret
NESTED_END RhpGcPollRare, _TEXT

        end
