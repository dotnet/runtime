;; Licensed to the .NET Foundation under one or more agreements.
;; The .NET Foundation licenses this file to you under the MIT license.

#include "AsmMacros.h"

    TEXTAREA

    EXTERN RhpCidResolve
    EXTERN __guard_check_icall_fptr

;; RhpInterfaceDispatch, RhpInterfaceDispatchGuarded and RhpDispatchResolve are shared with CoreCLR,
;; see runtime/arm64/StubDispatch.asm

;; Macro that generates slow path for an interface dispatch.
;; FunctionName: the name of the dispatch entry point
;; Guarded: if non-zero, validate indirect call targets using Control Flow Guard
    MACRO
        INTERFACE_DISPATCH_SLOW $FunctionName, $Guarded

;; x11: interface dispatch cell, arguments passed in registers and stack space as normal
    NESTED_ENTRY Rhp$FunctionName

        ;; NOTE: StackFrameIterator::UnwindInterfaceDispatchSlowThunk hard-codes the frame layout
        PROLOG_WITH_TRANSITION_BLOCK

        ;; x0 still contains 'this'
        mov         x1, x11
        bl          RhpCidResolve

    ALTERNATE_ENTRY ReturnFrom$FunctionName

    IF "$Guarded" != "0"
        ;; The validator takes the target in x15 and preserves x0-x8, x15, and all float registers.
        mov         x15, x0
        adrp        x16, __guard_check_icall_fptr
        ldr         x16, [x16, __guard_check_icall_fptr]
        blr         x16
        mov         x0, x15
    ENDIF

        mov         x9, x0

        EPILOG_WITH_TRANSITION_BLOCK_TAILCALL
        EPILOG_BRANCH_REG x9

    NESTED_END Rhp$FunctionName

    MEND

    INTERFACE_DISPATCH_SLOW InterfaceDispatchSlow, 0
    INTERFACE_DISPATCH_SLOW InterfaceDispatchSlowGuarded, 1

    END
