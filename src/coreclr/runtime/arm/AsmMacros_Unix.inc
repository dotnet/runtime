// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

.macro LEAF_ENTRY Name, Section
        .thumb_func
        .global C_FUNC(\Name)
        .type \Name, %function
C_FUNC(\Name):
        .fnstart
.endm

.macro NESTED_ENTRY Name, Section, Handler
        LEAF_ENTRY \Name, \Section
        .ifnc \Handler, NoHandler
        .personality C_FUNC(\Handler)
        .endif
.endm

.macro NESTED_END Name, Section
        LEAF_END \Name, \Section
.endm

.macro PATCH_LABEL Name
        .thumb_func
        .global C_FUNC(\Name)
C_FUNC(\Name):
.endm

.macro LEAF_END Name, Section
        .size \Name, .-\Name
        .fnend
.endm

.macro LEAF_END_MARKED Name, Section
        .thumb_func
        .global C_FUNC(\Name\()_End)
C_FUNC(\Name\()_End):
        LEAF_END \Name, \Section
        // make sure this symbol gets its own address
        nop
.endm

.macro NESTED_END_MARKED Name, Section
        LEAF_END_MARKED \Name, \Section
.endm

.macro GLOBAL_LABEL Name
        .global C_FUNC(\Name)
C_FUNC(\Name):
.endm

.macro ALTERNATE_ENTRY Name
        .global C_FUNC(\Name)
        .type \Name, %function
C_FUNC(\Name):
.endm

.macro PREPARE_EXTERNAL_VAR Name, HelperReg
        movw \HelperReg, #:lower16:C_FUNC(\Name) - (. + 12)
        movt \HelperReg, #:upper16:C_FUNC(\Name) - (. + 8)
        add \HelperReg, pc
.endm

.macro PREPARE_EXTERNAL_VAR_INDIRECT Name, HelperReg
        movw \HelperReg, #:lower16:C_FUNC(\Name) - (. + 12)
        movt \HelperReg, #:upper16:C_FUNC(\Name) - (. + 8)
        add \HelperReg, pc
        ldr \HelperReg, [\HelperReg]
.endm

.macro push_nonvol_reg Register
        push \Register
        .save \Register
.endm

.macro pop_nonvol_reg Register
        pop \Register
.endm

.macro vpush_nonvol_reg Register
        vpush \Register
        .vsave \Register
.endm

.macro vpop_nonvol_reg Register
        vpop \Register
.endm

.macro alloc_stack Size
        sub sp, sp, (\Size)
        .pad #(\Size)
.endm

.macro free_stack Size
        add sp, sp, (\Size)
.endm

.macro POP_CALLEE_SAVED_REGISTERS
        pop_nonvol_reg "{r4-r11, lr}"
.endm

.macro PUSH_CALLEE_SAVED_REGISTERS
        push_nonvol_reg "{r4-r11, lr}"
.endm

.macro push_register Reg
        push \Reg
.endm

.macro push_argument_register Reg
        push_register \Reg
.endm

.macro PUSH_ARGUMENT_REGISTERS
        push {r0-r3}
        .save {r0-r3}
.endm

.macro pop_register Reg
        pop \Reg
.endm

.macro pop_argument_register Reg
        pop_register \Reg
.endm

.macro POP_ARGUMENT_REGISTERS
        pop {r0-r3}
.endm

.macro EMIT_BREAKPOINT
#ifdef __armv6__
        .inst 0xe7f001f0
#else
        .inst.w 0xde01
#endif
.endm

.macro PROLOG_PUSH RegList
        push_nonvol_reg "\RegList"
.endm

.macro PROLOG_VPUSH RegList
        vpush_nonvol_reg "\RegList"
.endm

.macro PROLOG_STACK_ALLOC Size
        sub sp, sp, #\Size
        .pad #\Size
.endm

.macro PROLOG_STACK_SAVE Register
        .setfp \Register, sp
        mov \Register, sp
.endm

.macro PROLOG_STACK_SAVE_OFFSET Register, Offset
        .setfp \Register, sp, \Offset
        add \Register, sp, \Offset
.endm

.macro EPILOG_STACK_RESTORE Register
        mov sp, \Register
.endm

.macro EPILOG_STACK_RESTORE_OFFSET Register, Offset
        sub \Register, \Offset
        mov sp, \Register
.endm

.macro EPILOG_STACK_FREE Size
        add sp, sp, #\Size
        .pad #-\Size
.endm

.macro EPILOG_BRANCH Target
        b \Target
.endm

.macro EPILOG_BRANCH_REG reg
        bx \reg
.endm

.macro EPILOG_POP RegList
        pop_nonvol_reg "\RegList"
.endm

.macro EPILOG_VPOP RegList
        vpop_nonvol_reg "\RegList"
.endm

//-----------------------------------------------------------------------------
// Macro used to check (in debug builds only) whether the stack is 64-bit aligned (a requirement before calling
// out into C++/OS code). Invoke this directly after your prolog (if the stack frame size is fixed) or directly
// before a call (if you have a frame pointer and a dynamic stack). A breakpoint will be invoked if the stack
// is misaligned.
//
.macro CHECK_STACK_ALIGNMENT

#ifdef _DEBUG
        push {r0}
        add r0, sp, #4
        tst r0, #7
        pop {r0}
        beq 0f
        EMIT_BREAKPOINT
0:
#endif
.endm

// Loads a 32bit constant into destination register
.macro MOV32 DestReg, Constant
        movw \DestReg, #((\Constant) & 0xFFFF)
        movt \DestReg, #((\Constant) >> 16)
.endm

// thumb with PIC version
.macro INLINE_GET_TLS_VAR Var
        ldr     r0, 2f
1:
        add     r0, pc, r0
        bl      __tls_get_addr
        b       3f

        // Inline data
        // LLVM assembler has no concept of subsections and this is not expressible as
        // cross-section relocation.
        .p2align 2
2:
        .extern \Var
        .type \Var, tls_object
        .long  \Var(TLSGD) + (2b - 1b - 4)
3:
.endm

//-----------------------------------------------------------------------------
// The following group of macros assist in implementing prologs and epilogs for methods that set up TransitionFrame.
//
// PROLOG_WITH_TRANSITION_BLOCK should be called first in the method and comprises the entire prolog
// (i.e. don't modify SP after calling this).
//
// Stack layout:
//
// extra locals
// FloatCalleeSavedRegisters (d8 - d15) if pushCalleeSavedFloatRegs=1
// FloatArgumentRegisters (d0 - d7) if saveFpArgs=1
// padding
// struct TransitionBlock
// {
//     CalleeSavedRegisters (r4 - r11, lr)
//     ArgumentRegisters (r0 - r3)
// }
// Stack arguments
//
// r7 points at the saved r7 in CalleeSavedRegisters.
//
// pushCalleeSavedFloatRegs - Optional parameter. If set to 1, the macro will also save
//                            the callee-saved floating point registers (d8-d15) to the stack.
//                            These registers are NOT restored by the EPILOG_WITH_TRANSITION_BLOCK variants.
//
.macro PROLOG_WITH_TRANSITION_BLOCK extraLocals = 0, saveFpArgs = 1, pushArgRegs = 0, pushCalleeSavedFloatRegs = 0

        __PWTB_FloatCalleeSavedRegisters = \extraLocals
        __PWTB_SaveFPArgs = \saveFpArgs
        __PWTB_PushCalleeSavedFloatRegs = \pushCalleeSavedFloatRegs

        // If pushCalleeSavedFloatRegs is specified, reserve space for d8-d15 (8 registers * 8 bytes = 64 bytes)
        .if (__PWTB_PushCalleeSavedFloatRegs == 1)
                .if ((__PWTB_FloatCalleeSavedRegisters % 8) != 0)
                __PWTB_FloatCalleeSavedRegisters = __PWTB_FloatCalleeSavedRegisters + 4
                .endif
                __PWTB_FloatArgumentRegisters = __PWTB_FloatCalleeSavedRegisters + 64
        .else
                __PWTB_FloatArgumentRegisters = \extraLocals
        .endif

        .if (__PWTB_SaveFPArgs == 1)
                .if ((__PWTB_FloatArgumentRegisters % 8) != 0)
                __PWTB_FloatArgumentRegisters = __PWTB_FloatArgumentRegisters + 4
                .endif

                __PWTB_TransitionBlock = __PWTB_FloatArgumentRegisters + 8 * 8 + 4 // 8 floating point registers + padding
        .else
                .if ((__PWTB_FloatArgumentRegisters % 8) == 0)
                __PWTB_FloatArgumentRegisters = __PWTB_FloatArgumentRegisters + 4
                .endif

                __PWTB_TransitionBlock = __PWTB_FloatArgumentRegisters
        .endif

        __PWTB_StackAlloc = __PWTB_TransitionBlock
        __PWTB_ArgumentRegisters = __PWTB_StackAlloc + 36

        .ifnc \pushArgRegs, DoNotPushArgRegs
                PUSH_ARGUMENT_REGISTERS
        .endif

        PUSH_CALLEE_SAVED_REGISTERS
        PROLOG_STACK_SAVE_OFFSET r7, #12
        // let r7 point the saved r7 in the stack (clang FP style)

        alloc_stack     __PWTB_StackAlloc

        .if (__PWTB_SaveFPArgs == 1)
                add r6, sp, #(__PWTB_FloatArgumentRegisters)
                vstm r6, {d0-d7}
        .endif

        // Save callee-saved floating point registers if requested
        .if (__PWTB_PushCalleeSavedFloatRegs == 1)
                add r6, sp, #(__PWTB_FloatCalleeSavedRegisters)
                vstm r6, {d8-d15}
        .endif

        CHECK_STACK_ALIGNMENT

        END_PROLOGUE

.endm

.macro EPILOG_WITH_TRANSITION_BLOCK_RETURN

        free_stack __PWTB_StackAlloc
        POP_CALLEE_SAVED_REGISTERS
        free_stack 16
        bx lr

.endm

.macro EPILOG_WITH_TRANSITION_BLOCK_TAILCALL

        .if (__PWTB_SaveFPArgs == 1)
                add r6, sp, #(__PWTB_FloatArgumentRegisters)
                vldm r6, {d0-d7}
        .endif

        free_stack __PWTB_StackAlloc
        POP_CALLEE_SAVED_REGISTERS
        POP_ARGUMENT_REGISTERS

.endm

// Frame of the GC suspension hijack targets. NativeAOT links it into the Thread as a PInvokeTransitionFrame
// described by BITMASK. CoreCLR's HijackArgs mirrors this layout.
// Call this macro first in the method (no further prolog instructions can be added after this).
//
//  threadReg     : register containing the Thread* (this will be preserved).
//  trashReg      : register that can be trashed by this macro
//  BITMASK       : value to initialize m_dwFlags field with (register or #constant)
.macro PUSH_PROBE_FRAME threadReg, trashReg, BITMASK
    // Define the method prolog, allocating enough stack space for the PInvokeTransitionFrame and saving
    // incoming register values into it.
    PROLOG_VPUSH        "{d0-d3}"           // Save d0-d3 which can have the floating point return value
    PROLOG_STACK_ALLOC  4                   // Alignment
    PROLOG_PUSH         "{r0-r2}"           // Save return registers (r0-r2)
    PROLOG_STACK_ALLOC  4                   // Space for caller's SP
    PROLOG_PUSH         "{r4-r10}"          // Save non-volatile registers
    PROLOG_STACK_ALLOC  8                   // Space for flags and Thread*
    PROLOG_PUSH         "{r11,lr}"          // Save caller's frame pointer and return address

    str         \threadReg, [sp, #8]
    mov         \trashReg, \BITMASK
    str         \trashReg, [sp, #12]

    // Compute SP value at entry to this method and save it in slot of the frame.
    add         \trashReg, sp, #(16 * 4 + 4 * 8)
    str         \trashReg, [sp, #(11 * 4)]
.endm

//
// Remove the frame from a previous call to PUSH_PROBE_FRAME from the top of the stack and restore preserved
// registers and return value to their values from before the probe was called (while also updating any
// object refs or byrefs).
//
.macro POP_PROBE_FRAME
    EPILOG_POP          "{r11,lr}"          // Restore caller's frame pointer and return address
    EPILOG_STACK_FREE   8                   // Discard flags and Thread*
    EPILOG_POP          "{r4-r10}"          // Restore non-volatile registers
    EPILOG_STACK_FREE   4                   // Discard caller's SP
    EPILOG_POP          "{r0-r2}"           // Restore return registers (r0-r2)
    EPILOG_STACK_FREE   4                   // Discard alignment
    EPILOG_VPOP         "{d0-d3}"           // Restore d0-d3 which can have the floating point return value
.endm
