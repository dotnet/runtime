;; Licensed to the .NET Foundation under one or more agreements.
;; The .NET Foundation licenses this file to you under the MIT license.

include AsmMacros.inc


EXTERN RhpCidResolve : PROC

EXTERN __guard_check_icall_fptr : QWORD

;; RhpInterfaceDispatch, RhpInterfaceDispatchGuarded and RhpDispatchResolve are shared with CoreCLR,
;; see runtime/amd64/StubDispatch.asm

;; Macro that generates slow path for an interface dispatch.
;; FunctionName: the name of the dispatch entry point
;; Guarded: if non-zero, validate indirect call targets using Control Flow Guard
INTERFACE_DISPATCH_SLOW macro FunctionName, Guarded

;; r11: interface dispatch cell, arguments passed in registers and stack space as normal
NESTED_ENTRY Rhp&FunctionName, _TEXT

        ;; NOTE: StackFrameIterator::UnwindInterfaceDispatchSlowThunk hard-codes the frame layout
        PROLOG_WITH_TRANSITION_BLOCK

        ;; rcx still contains 'this'
        mov             rdx, r11
        call            RhpCidResolve

ALTERNATE_ENTRY ReturnFrom&FunctionName

if Guarded ne 0
        ;; The validator takes the target in rcx and preserves rcx, r10, and all float registers.
        mov             rcx, rax
        call            [__guard_check_icall_fptr]
        mov             rax, rcx
endif

        EPILOG_WITH_TRANSITION_BLOCK_TAILCALL
        TAILJMP_RAX

NESTED_END Rhp&FunctionName, _TEXT

        endm

        INTERFACE_DISPATCH_SLOW InterfaceDispatchSlow, 0
        INTERFACE_DISPATCH_SLOW InterfaceDispatchSlowGuarded, 1

end
