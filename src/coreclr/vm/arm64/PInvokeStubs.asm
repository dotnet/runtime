; Licensed to the .NET Foundation under one or more agreements.
; The .NET Foundation licenses this file to you under the MIT license.

#include "ksarm64.h"

#include "asmconstants.h"

#include "asmmacros.h"


    IMPORT JIT_PInvokeEndRarePath

    IMPORT g_TrapReturningThreads


    TEXTAREA

; ------------------------------------------------------------------
; JIT_PInvokeBegin helper
;
; in:
; x0 = InlinedCallFrame*
;
        LEAF_ENTRY JIT_PInvokeBegin

            ;; set first slot to the value of InlinedCallFrame identifier (checked by runtime code)
            mov     x9, #FRAMETYPE_InlinedCallFrame
            str     x9, [x0]

            str     xzr, [x0, #InlinedCallFrame__m_Datum]

            mov     x9, sp
            str     x9, [x0, #InlinedCallFrame__m_pCallSiteSP]
            str     fp, [x0, #InlinedCallFrame__m_pCalleeSavedFP]
            str     lr, [x0, #InlinedCallFrame__m_pCallerReturnAddress]

            ;; x0 = GetThread(), TRASHES x9
            INLINE_GETTHREAD x10, x9

            ;; pFrame->m_Next = pThread->m_pFrame;
            ldr     x9, [x10, #Thread_m_pFrame]
            str     x9, [x0, #Frame__m_Next]

            ;; pThread->m_pFrame = pFrame;
            str     x0, [x10, #Thread_m_pFrame]

            ;; pThread->m_fPreemptiveGCDisabled = 0
            str     wzr, [x10, #Thread_m_fPreemptiveGCDisabled]

            ret

        LEAF_END

; ------------------------------------------------------------------
; JIT_PInvokeEnd helper
;
; in:
; x0 = InlinedCallFrame*
;
        LEAF_ENTRY JIT_PInvokeEnd

            ;; x1 = GetThread(), TRASHES x2
            INLINE_GETTHREAD x1, x2

            ;; x0 = pFrame
            ;; x1 = pThread

            ;; pThread->m_fPreemptiveGCDisabled = 1
            mov     x9, 1
            str     w9, [x1, #Thread_m_fPreemptiveGCDisabled]

            ;; Check return trap
            ldr     x9, =g_TrapReturningThreads
            ldr     w9, [x9]
            cbnz    w9, RarePath

            ;; pThread->m_pFrame = pFrame->m_Next
            ldr     x9, [x0, #Frame__m_Next]
            str     x9, [x1, #Thread_m_pFrame]

            ret

RarePath
            b       JIT_PInvokeEndRarePath

        LEAF_END


; Must be at very end of file
        END
