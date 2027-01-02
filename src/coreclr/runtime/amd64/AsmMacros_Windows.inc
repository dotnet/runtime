; Licensed to the .NET Foundation under one or more agreements.
; The .NET Foundation licenses this file to you under the MIT license.

; Size of the home area for the register arguments that the Windows x64 ABI requires callers to allocate
SIZEOF_ARGUMENT_SHADOW_SPACE equ 20h

;
; Define macros to build unwind data for prologues.
;

push_nonvol_reg macro Reg

        .errnz ___STACK_ADJUSTMENT_FORBIDDEN, <push_nonvol_reg cannot be used after save_reg_postrsp>

        push    Reg
        .pushreg Reg

        endm

push_vol_reg macro Reg

        .errnz ___STACK_ADJUSTMENT_FORBIDDEN, push_vol_reg cannot be used after save_reg_postrsp

        push    Reg
        .allocstack 8

        endm

push_imm macro imm

        .errnz ___STACK_ADJUSTMENT_FORBIDDEN, push_vol_reg cannot be used after save_reg_postrsp

        push    imm
        .allocstack 8

        endm

push_eflags macro

        .errnz ___STACK_ADJUSTMENT_FORBIDDEN, push_eflags cannot be used after save_reg_postrsp

        pushfq
        .allocstack 8

        endm

alloc_stack macro Size

        .errnz ___STACK_ADJUSTMENT_FORBIDDEN, alloc_stack cannot be used after save_reg_postrsp

        sub     rsp, Size
        .allocstack Size

        endm

save_reg_frame macro Reg, FrameReg, Offset

        .erre ___FRAME_REG_SET, save_reg_frame cannot be used before set_frame

        mov     Offset[FrameReg], Reg
        .savereg Reg, Offset

        endm

save_reg_postrsp macro Reg, Offset

        .errnz ___FRAME_REG_SET, save_reg_postrsp cannot be used after set_frame

        mov     Offset[rsp], Reg
        .savereg Reg, Offset

        ___STACK_ADJUSTMENT_FORBIDDEN = 1

        endm

save_xmm128_frame macro Reg, FrameReg, Offset

        .erre ___FRAME_REG_SET, save_xmm128_frame cannot be used before set_frame

        movdqa  Offset[FrameReg], Reg
        .savexmm128 Reg, Offset

        endm

save_xmm128_postrsp macro Reg, Offset

        .errnz ___FRAME_REG_SET, save_reg_postrsp cannot be used after set_frame

        movdqa  Offset[rsp], Reg
        .savexmm128 Reg, Offset

        ___STACK_ADJUSTMENT_FORBIDDEN = 1

        endm

set_frame macro Reg, Offset

        .errnz ___FRAME_REG_SET, set_frame cannot be used more than once

if Offset

        lea     Reg, Offset[rsp]

else

        mov     reg, rsp

endif

        .setframe Reg, Offset
        ___FRAME_REG_SET = 1

        endm

END_PROLOGUE macro

        .endprolog

        endm


;
; Define function entry/end macros.
;

LEAF_ENTRY macro Name, Section

Section segment para 'CODE'

        align   16

        public  Name
Name    proc

        endm

LEAF_END macro Name, section

Name    endp

Section ends

        endm

LEAF_END_MARKED macro Name, section
        public Name&_End
Name&_End label qword

Name    endp

        ; this nop is important to keep the label in
        ; the right place in the face of BBT
        nop

Section ends

        endm

NESTED_ENTRY macro Name, Section, Handler

Section segment para 'CODE'

        align   16

        public  Name

ifb <Handler>

Name    proc    frame

else

Name    proc    frame:Handler

endif

        ___FRAME_REG_SET = 0
        ___STACK_ADJUSTMENT_FORBIDDEN = 0

        endm

NESTED_END macro Name, section

Name    endp

Section ends

        endm

NESTED_END_MARKED macro Name, section
        public Name&_End
Name&_End label qword

Name    endp

Section ends

        endm

;
; Define alternate entry macro.
;
ALTERNATE_ENTRY macro Name
        public Name
Name label proc
        endm

LABELED_RETURN_ADDRESS macro Name

Name label proc
PUBLIC Name
        endm

;
; Useful for enabling C++ to know where to patch code at runtime.
;
PATCH_LABEL macro Name
        public Name
Name::
        endm

;
; Appropriate instructions for certain specific scenarios:
;  - REPRET: should be used as the return instruction when the return is a branch
;            target or immediately follows a conditional branch
;  - TAILJMP_RAX: ("jmp rax") should be used for tailcalls, this emits an instruction
;            sequence which is recognized by the unwinder as a valid epilogue terminator
;
REPRET      TEXTEQU <DB 0F3h, 0C3h>
TAILJMP_RAX TEXTEQU <DB 048h, 0FFh, 0E0h>

NOP_2_BYTE macro

        xchg ax,ax

        endm

NOP_3_BYTE macro

        nop dword ptr [rax]

        endm

PUSH_CALLEE_SAVED_REGISTERS macro

        push_nonvol_reg r15
        push_nonvol_reg r14
        push_nonvol_reg r13
        push_nonvol_reg r12
        push_nonvol_reg rbp
        push_nonvol_reg rbx
        push_nonvol_reg rsi
        push_nonvol_reg rdi

        endm

SAVE_CALLEE_SAVED_REGISTERS macro ofs

        save_reg_postrsp    rdi, ofs + 0h
        save_reg_postrsp    rsi, ofs + 8h
        save_reg_postrsp    rbx, ofs + 10h
        save_reg_postrsp    rbp, ofs + 18h
        save_reg_postrsp    r12, ofs + 20h
        save_reg_postrsp    r13, ofs + 28h
        save_reg_postrsp    r14, ofs + 30h
        save_reg_postrsp    r15, ofs + 38h

        endm

POP_CALLEE_SAVED_REGISTERS macro

        pop             rdi
        pop             rsi
        pop             rbx
        pop             rbp
        pop             r12
        pop             r13
        pop             r14
        pop             r15

        endm

SAVE_ARGUMENT_REGISTERS macro ofs

        save_reg_postrsp rcx, ofs + 0h
        save_reg_postrsp rdx, ofs + 8h
        save_reg_postrsp r8,  ofs + 10h
        save_reg_postrsp r9,  ofs + 18h

        endm

RESTORE_ARGUMENT_REGISTERS macro ofs

        mov             rcx, [rsp + ofs + 0h]
        mov             rdx, [rsp + ofs + 8h]
        mov             r8,  [rsp + ofs + 10h]
        mov             r9,  [rsp + ofs + 18h]

        endm

SAVE_FLOAT_ARGUMENT_REGISTERS macro ofs

        save_xmm128_postrsp xmm0, ofs
        save_xmm128_postrsp xmm1, ofs + 10h
        save_xmm128_postrsp xmm2, ofs + 20h
        save_xmm128_postrsp xmm3, ofs + 30h

        endm

RESTORE_FLOAT_ARGUMENT_REGISTERS macro ofs

        movdqa          xmm0, [rsp + ofs]
        movdqa          xmm1, [rsp + ofs + 10h]
        movdqa          xmm2, [rsp + ofs + 20h]
        movdqa          xmm3, [rsp + ofs + 30h]

        endm

_tls_array     equ 58h     ;; offsetof(TEB, ThreadLocalStoragePointer)

;;
;; __declspec(thread) variable
;;
INLINE_GET_TLS_VAR macro destReg, trashReg, variable
    EXTERN _tls_index : DWORD
    EXTERN variable:DWORD

;;
;; construct 'eax' from 'rax' so that the register size and data size match
;;
;; BEWARE: currently only r10 is allowed as destReg from the r8-r15 set.
;;
ifidni <destReg>, <r10>
destRegDWORD EQU r10d
else
destRegDWORD TEXTEQU @CatStr( e, @SubStr( destReg, 2, 2 ) )
endif

    mov         destRegDWORD, [_tls_index]
    mov         trashReg, gs:[_tls_array]
    mov         trashReg, [trashReg + destReg * 8]
    mov         destRegDWORD, SECTIONREL variable
    add         destReg, trashReg

endm

;; GC type flags
GC_ALLOC_FINALIZE               equ 1

;-----------------------------------------------------------------------------
; The following group of macros assist in implementing prologs and epilogs for methods that set up TransitionFrame.
;
; PROLOG_WITH_TRANSITION_BLOCK should be called first in the method and comprises the entire prolog
; (i.e. don't modify RSP after calling this). The locals must be 8 byte aligned.
;
; Stack layout:
;
; outgoing argument shadow space (rcx, rdx, r8, r9)
; extra locals
; FloatCalleeSavedRegisters (xmm6 - xmm15) if calleeSavedFloatRegs=PushCalleeSavedFloatRegs
; FloatArgumentRegisters (xmm0 - xmm3)
; padding
; struct TransitionBlock
; {
;     CalleeSavedRegisters (rdi, rsi, rbx, rbp, r12 - r15)
;     return address
; }
; ArgumentRegisters (rcx, rdx, r8, r9) in the caller's shadow space
; Stack arguments
;
PROLOG_WITH_TRANSITION_BLOCK macro extraLocals := <0>, calleeSavedFloatRegs := <DoNotPushCalleeSavedFloatRegs>, stackAllocOnEntry := <0>, stackAllocSpill1, stackAllocSpill2, stackAllocSpill3

        __PWTB_FloatArgumentRegisters = SIZEOF_ARGUMENT_SHADOW_SPACE + extraLocals

        if (__PWTB_FloatArgumentRegisters mod 16) ne 0
        __PWTB_FloatArgumentRegisters = __PWTB_FloatArgumentRegisters + 8
        endif

        ifidn <calleeSavedFloatRegs>, <PushCalleeSavedFloatRegs>
        __PWTB_FloatCalleeSavedRegisters = __PWTB_FloatArgumentRegisters
        __PWTB_FloatArgumentRegisters = __PWTB_FloatArgumentRegisters + 10 * 16
        endif

        __PWTB_StackAlloc = __PWTB_FloatArgumentRegisters + 4 * 16 + 8
        __PWTB_TransitionBlock = __PWTB_StackAlloc
        __PWTB_ArgumentRegisters = __PWTB_StackAlloc + 9 * 8

        .errnz stackAllocOnEntry ge 4*8, Max supported stackAllocOnEntry is 3*8

        if stackAllocOnEntry gt 0
        .allocstack stackAllocOnEntry
        endif

        ; PUSH_CALLEE_SAVED_REGISTERS expanded here

        if stackAllocOnEntry lt 8
        push_nonvol_reg r15
        endif

        if stackAllocOnEntry lt 2*8
        push_nonvol_reg r14
        endif

        if stackAllocOnEntry lt 3*8
        push_nonvol_reg r13
        endif

        push_nonvol_reg r12
        push_nonvol_reg rbp
        push_nonvol_reg rbx
        push_nonvol_reg rsi
        push_nonvol_reg rdi

        alloc_stack     __PWTB_StackAlloc
        SAVE_ARGUMENT_REGISTERS __PWTB_ArgumentRegisters
        SAVE_FLOAT_ARGUMENT_REGISTERS __PWTB_FloatArgumentRegisters

        ifidn <calleeSavedFloatRegs>, <PushCalleeSavedFloatRegs>
        movdqa  [rsp + __PWTB_FloatCalleeSavedRegisters], xmm6
        movdqa  [rsp + __PWTB_FloatCalleeSavedRegisters + 10h], xmm7
        movdqa  [rsp + __PWTB_FloatCalleeSavedRegisters + 20h], xmm8
        movdqa  [rsp + __PWTB_FloatCalleeSavedRegisters + 30h], xmm9
        movdqa  [rsp + __PWTB_FloatCalleeSavedRegisters + 40h], xmm10
        movdqa  [rsp + __PWTB_FloatCalleeSavedRegisters + 50h], xmm11
        movdqa  [rsp + __PWTB_FloatCalleeSavedRegisters + 60h], xmm12
        movdqa  [rsp + __PWTB_FloatCalleeSavedRegisters + 70h], xmm13
        movdqa  [rsp + __PWTB_FloatCalleeSavedRegisters + 80h], xmm14
        movdqa  [rsp + __PWTB_FloatCalleeSavedRegisters + 90h], xmm15
        endif

        if stackAllocOnEntry ge 3*8
        mov stackAllocSpill3, [rsp + __PWTB_StackAlloc + 28h]
        save_reg_postrsp    r13, __PWTB_StackAlloc + 28h
        endif

        if stackAllocOnEntry ge 2*8
        mov stackAllocSpill2, [rsp + __PWTB_StackAlloc + 30h]
        save_reg_postrsp    r14, __PWTB_StackAlloc + 30h
        endif

        if stackAllocOnEntry ge 8
        mov stackAllocSpill1, [rsp + __PWTB_StackAlloc + 38h]
        save_reg_postrsp    r15, __PWTB_StackAlloc + 38h
        endif

        END_PROLOGUE

        endm

EPILOG_WITH_TRANSITION_BLOCK macro

        add rsp, __PWTB_StackAlloc
        POP_CALLEE_SAVED_REGISTERS

        endm

EPILOG_WITH_TRANSITION_BLOCK_RETURN macro

        add rsp, __PWTB_StackAlloc
        POP_CALLEE_SAVED_REGISTERS
        ret

        endm

EPILOG_WITH_TRANSITION_BLOCK_TAILCALL macro

        RESTORE_FLOAT_ARGUMENT_REGISTERS __PWTB_FloatArgumentRegisters
        RESTORE_ARGUMENT_REGISTERS __PWTB_ArgumentRegisters
        add rsp, __PWTB_StackAlloc
        POP_CALLEE_SAVED_REGISTERS

        endm

;
; Frame of the GC suspension hijack targets. NativeAOT links it into the Thread as a PInvokeTransitionFrame
; described by BITMASK. CoreCLR's HijackArgs mirrors this layout.
;
; On entry:
;  - the return address to resume at is on the top of the stack
;  - BITMASK: bitmask describing pushes, a volatile register or a constant
;  - RAX: managed function return value, may be an object or byref
;  - RCX: managed function return value (async continuation), may be an object
;  - RDX, R8, R9: may contain objects or byrefs at the hijack point
;  - preserved regs: need to stay preserved, may contain objects or byrefs
;
; INVARIANTS
; - The macro assumes it is called from a prolog, prior to a frame pointer being setup.
; - All preserved registers remain unchanged from their values in managed code.
;
PUSH_PROBE_FRAME macro threadReg, trashReg, BITMASK

    push_vol_reg    r9                          ; save R9, it might contain an objectref
    push_vol_reg    r8                          ; save R8, it might contain an objectref
    push_vol_reg    rdx                         ; save RDX, it might contain an objectref
    push_vol_reg    rcx                         ; save RCX, it might contain an objectref (async continuation)
    push_vol_reg    rax                         ; save RAX, it might contain an objectref
    lea             trashReg, [rsp + 30h]
    push_vol_reg    trashReg                    ; save caller's RSP
    push_nonvol_reg r15                         ; save preserved registers
    push_nonvol_reg r14                         ;   ..
    push_nonvol_reg r13                         ;   ..
    push_nonvol_reg r12                         ;   ..
    push_nonvol_reg rdi                         ;   ..
    push_nonvol_reg rsi                         ;   ..
    push_nonvol_reg rbx                         ;   ..
    push_vol_reg    BITMASK                     ; save the register bitmask passed in by caller
    push_vol_reg    threadReg                   ; Thread * (unused by stackwalker)
    push_nonvol_reg rbp                         ; save caller's RBP
    mov             trashReg, [rsp + 16*8]      ; Find the return address
    push_vol_reg    trashReg                    ; save m_RIP
    lea             trashReg, [rsp + 0]         ; trashReg == address of frame (the saved m_RIP)

    ; allocate scratch space (20h home space + 40h for xmm0..xmm3)
    alloc_stack     20h + 40h

    ; save xmm argument registers in case they contain live values at the hijack point
    movdqa          [rsp + 20h + 00h], xmm0
    movdqa          [rsp + 20h + 10h], xmm1
    movdqa          [rsp + 20h + 20h], xmm2
    movdqa          [rsp + 20h + 30h], xmm3

endm

;
; Remove the frame from a previous call to PUSH_PROBE_FRAME from the top of the stack and restore preserved
; registers and return value to their values from before the probe was called (while also updating any
; object refs or byrefs).
;
POP_PROBE_FRAME macro
    movdqa      xmm0, [rsp + 20h + 00h]
    movdqa      xmm1, [rsp + 20h + 10h]
    movdqa      xmm2, [rsp + 20h + 20h]
    movdqa      xmm3, [rsp + 20h + 30h]
    add         rsp, 20h + 40h + 8  ; deallocate scratch space and discard saved m_RIP
    pop         rbp
    pop         rax     ; discard Thread*
    pop         rax     ; discard BITMASK
    pop         rbx
    pop         rsi
    pop         rdi
    pop         r12
    pop         r13
    pop         r14
    pop         r15
    pop         rax     ; discard caller RSP
    pop         rax
    pop         rcx
    pop         rdx
    pop         r8
    pop         r9
endm
