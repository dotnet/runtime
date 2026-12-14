// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

.macro NESTED_ENTRY Name, Section, Handler
    LEAF_ENTRY \Name, \Section
    .ifnc \Handler, NoHandler
        .cfi_personality 0x1B, C_FUNC(\Handler) // 0x1B == DW_EH_PE_pcrel | DW_EH_PE_sdata4
    .endif
.endm

.macro NESTED_END Name, Section
    LEAF_END \Name, \Section
.endm

.macro PATCH_LABEL Name
    .global C_FUNC(\Name)
C_FUNC(\Name):
.endm

.macro LEAF_ENTRY Name, Section
    .global C_FUNC(\Name)
    .type \Name, %function
C_FUNC(\Name):
    .cfi_startproc
.endm

.macro LEAF_END Name, Section
    .size \Name, .-\Name
    .cfi_endproc
.endm

.macro LEAF_END_MARKED Name, Section
C_FUNC(\Name\()_End):
    .global C_FUNC(\Name\()_End)
    LEAF_END \Name, \Section
    // make sure this symbol gets its own address
    nop
.endm

.macro ALTERNATE_ENTRY Name
        .global C_FUNC(\Name)
        .hidden C_FUNC(\Name)
C_FUNC(\Name):
.endm

.macro LABELED_RETURN_ADDRESS Name
        .global C_FUNC(\Name)
        .hidden C_FUNC(\Name)
C_FUNC(\Name):
.endm

.macro PREPARE_EXTERNAL_VAR Name, HelperReg
    lla \HelperReg, C_FUNC(\Name)
.endm

.macro PREPARE_EXTERNAL_VAR_INDIRECT_W Name, HelperReg
    la \HelperReg, C_FUNC(\Name)
    lw \HelperReg, 0(\HelperReg)
.endm

// Sizes outside the 12-bit immediate range trash t0.
.macro PROLOG_STACK_ALLOC Size
    .if (\Size > 2047) || (\Size < -2048)
        li t0, -\Size
        add sp, sp, t0
    .else
        addi sp, sp, -\Size
    .endif
    .cfi_adjust_cfa_offset \Size
.endm

// Sizes outside the 12-bit immediate range trash t0.
.macro EPILOG_STACK_FREE Size
    .if (\Size > 2047) || (\Size < -2048)
        li t0, \Size
        add sp, sp, t0
    .else
        addi sp, sp, \Size
    .endif
    .cfi_adjust_cfa_offset -\Size
.endm

.macro PROLOG_SAVE_REG reg, ofs
    sd \reg, \ofs(sp)
    .cfi_rel_offset \reg, \ofs
.endm

.macro PROLOG_SAVE_REG_PAIR reg1, reg2, ofs, __def_cfa_save=0
    sd \reg1, \ofs(sp)
    sd \reg2, (\ofs+8)(sp)
    .cfi_rel_offset \reg1, \ofs
    .cfi_rel_offset \reg2, \ofs + 8
    .if (\__def_cfa_save == 1)
        mv fp, sp
        .cfi_def_cfa_register fp
    .endif
.endm

.macro PROLOG_SAVE_REG_PAIR_INDEXED reg1, reg2, ssize, __def_cfa_save=1
    addi sp, sp, -\ssize
    .cfi_adjust_cfa_offset \ssize

    sd \reg1, 0(sp)
    sd \reg2, 8(sp)

    .cfi_rel_offset \reg1, 0
    .cfi_rel_offset \reg2, 8
    .if (\__def_cfa_save == 1)
        mv fp, sp
        .cfi_def_cfa_register fp
    .endif
.endm

.macro PROLOG_SAVE_REG_PAIR_NO_FP_INDEXED reg1, reg2, ssize
    addi  sp, sp, -\ssize
    .cfi_adjust_cfa_offset  \ssize

    sd  \reg1, 0(sp)
    sd  \reg2, 8(sp)

    .cfi_rel_offset  \reg1, 0
    .cfi_rel_offset  \reg2, 8
.endm

.macro EPILOG_STACK_RESTORE
    ori  sp, fp, 0
    .cfi_restore sp
.endm

.macro EPILOG_RESTORE_REG reg, ofs
    ld  \reg, (\ofs)(sp)
    .cfi_restore \reg
.endm

// Restoring fp requires sp == fp if fp is the CFA register.
.macro EPILOG_RESTORE_REG_PAIR reg1, reg2, ofs
    .ifc \reg1, fp
        .cfi_def_cfa_register sp
    .endif
    ld  \reg2, (\ofs+8)(sp)
    ld  \reg1, (\ofs)(sp)
    .cfi_restore \reg2
    .cfi_restore \reg1
.endm

// Restoring fp requires sp == fp if fp is the CFA register.
.macro EPILOG_RESTORE_REG_PAIR_INDEXED reg1, reg2, ssize
    .ifc \reg1, fp
        .cfi_def_cfa_register sp
    .endif
    ld  \reg2, 8(sp)
    ld  \reg1, 0(sp)
    .cfi_restore \reg2
    .cfi_restore \reg1

    addi  sp, sp, \ssize
    .cfi_adjust_cfa_offset -\ssize
.endm

.macro EPILOG_RETURN
    ret
.endm

.macro EPILOG_BRANCH Target
    j \Target
.endm

.macro EPILOG_BRANCH_REG reg
    jr \reg
.endm

// Reserve 64 bytes of memory before calling  SAVE_ARGUMENT_REGISTERS
.macro SAVE_ARGUMENT_REGISTERS reg, ofs
    sd  a0, (\ofs)(\reg)
    sd  a1, (\ofs + 8)(\reg)
    sd  a2, (\ofs + 16)(\reg)
    sd  a3, (\ofs + 24)(\reg)
    sd  a4, (\ofs + 32)(\reg)
    sd  a5, (\ofs + 40)(\reg)
    sd  a6, (\ofs + 48)(\reg)
    sd  a7, (\ofs + 56)(\reg)
.endm

// Reserve 64 bytes of memory before calling  SAVE_FLOAT_ARGUMENT_REGISTERS
.macro SAVE_FLOAT_ARGUMENT_REGISTERS reg, ofs
    fsd  fa0, (\ofs)(\reg)
    fsd  fa1, (\ofs + 8)(\reg)
    fsd  fa2, (\ofs + 16)(\reg)
    fsd  fa3, (\ofs + 24)(\reg)
    fsd  fa4, (\ofs + 32)(\reg)
    fsd  fa5, (\ofs + 40)(\reg)
    fsd  fa6, (\ofs + 48)(\reg)
    fsd  fa7, (\ofs + 56)(\reg)
.endm

.macro RESTORE_ARGUMENT_REGISTERS reg, ofs
    ld  a0, (\ofs)(\reg)
    ld  a1, (\ofs + 8)(\reg)
    ld  a2, (\ofs + 16)(\reg)
    ld  a3, (\ofs + 24)(\reg)
    ld  a4, (\ofs + 32)(\reg)
    ld  a5, (\ofs + 40)(\reg)
    ld  a6, (\ofs + 48)(\reg)
    ld  a7, (\ofs + 56)(\reg)
.endm

.macro RESTORE_FLOAT_ARGUMENT_REGISTERS reg, ofs
    fld  fa0, (\ofs)(\reg)
    fld  fa1, (\ofs + 8)(\reg)
    fld  fa2, (\ofs + 16)(\reg)
    fld  fa3, (\ofs + 24)(\reg)
    fld  fa4, (\ofs + 32)(\reg)
    fld  fa5, (\ofs + 40)(\reg)
    fld  fa6, (\ofs + 48)(\reg)
    fld  fa7, (\ofs + 56)(\reg)
.endm

// Reserve 64 bytes of memory before calling  SAVE_CALLEESAVED_REGISTERS
.macro SAVE_CALLEESAVED_REGISTERS reg, ofs
    PROLOG_SAVE_REG_PAIR s1, s2, \ofs + 16
    PROLOG_SAVE_REG_PAIR s3, s4, \ofs + 32
    PROLOG_SAVE_REG_PAIR s5, s6, \ofs + 48
    PROLOG_SAVE_REG_PAIR s7, s8, \ofs + 64
    PROLOG_SAVE_REG_PAIR s9, s10, \ofs + 80
    PROLOG_SAVE_REG_PAIR s11, tp  \ofs + 96
    PROLOG_SAVE_REG      gp,  \ofs + 112
.endm

// Reserve 64 bytes of memory before calling  SAVE_FLOAT_CALLEESAVED_REGISTERS
.macro SAVE_FLOAT_CALLEESAVED_REGISTERS reg, ofs
// TODO RISCV NYI
    sw  ra, 0(zero)
.endm

.macro RESTORE_CALLEESAVED_REGISTERS reg, ofs
    EPILOG_RESTORE_REG      gp  \ofs + 112
    EPILOG_RESTORE_REG_PAIR s11, tp  \ofs + 96
    EPILOG_RESTORE_REG_PAIR s9, s10, \ofs + 80
    EPILOG_RESTORE_REG_PAIR s7, s8,  \ofs + 64
    EPILOG_RESTORE_REG_PAIR s5, s6,  \ofs + 48
    EPILOG_RESTORE_REG_PAIR s3, s4,  \ofs + 32
    EPILOG_RESTORE_REG_PAIR s1, s2,  \ofs + 16
.endm

.macro RESTORE_FLOAT_CALLEESAVED_REGISTERS reg, ofs
// TODO RISCV NYI
    sw  ra, 0(zero)
.endm

.macro EMIT_BREAKPOINT
    ebreak
.endm

//-----------------------------------------------------------------------------
// Macro used to check (in debug builds only) whether the stack is 16-bytes aligned (a requirement before calling
// out into C++/OS code). Invoke this directly after your prolog (if the stack frame size is fixed) or directly
// before a call (if you have a frame pointer and a dynamic stack). A breakpoint will be invoked if the stack
// is misaligned.
//
.macro  CHECK_STACK_ALIGNMENT

#ifdef _DEBUG
        andi    t4, sp, 0xf
        beq     t4, zero, 0f
        EMIT_BREAKPOINT
0:
#endif
.endm

.macro InterlockedOperationBarrier
    fence rw, rw
.endm

// Loads the address of a thread-local variable into the target register.
// The target register cannot be a0.
.macro INLINE_GET_TLS_VAR target, var, ofs = 0
    .ifc \target, a0
        .error "target cannot be a0"
    .endif

    addi sp, sp, -80
    sd ra,  64(sp)
    sd t1,  56(sp)
    sd a1,  48(sp)
    sd a2,  40(sp)
    sd a3,  32(sp)
    sd a4,  24(sp)
    sd a5,  16(sp)
    sd a6,   8(sp)
    sd a7,   0(sp)

    // global dynamic TLS, see https://github.com/riscv-non-isa/riscv-elf-psabi-doc/blob/eb2b2962/riscv-elf.adoc#global-dynamic
    la.tls.gd a0, \var
    call C_FUNC(__tls_get_addr)

    ld ra,  64(sp)
    ld t1,  56(sp)
    ld a1,  48(sp)
    ld a2,  40(sp)
    ld a3,  32(sp)
    ld a4,  24(sp)
    ld a5,  16(sp)
    ld a6,   8(sp)
    ld a7,   0(sp)
    addi sp, sp, 80

    add \target, a0, \ofs

    /*
    In the future we should switch to TLS descriptors. Its support was added in 2024 in glibc, musl, llvm, gcc and binutils,
    which is currently unavailable on majority devices. See https://maskray.me/blog/2024-01-23-riscv-tlsdesc-works

    When the support for TLS descriptors is available in NativeAOT baseline, actions to perform:
    * Apply this patch:
        ```
        --- a/src/coreclr/nativeaot/CMakeLists.txt
        +++ b/src/coreclr/nativeaot/CMakeLists.txt
        @@ -30,6 +30,8 @@ endif (CLR_CMAKE_HOST_UNIX)

        if(CLR_CMAKE_TARGET_ANDROID)
            add_definitions(-DFEATURE_EMULATED_TLS)
        +elseif(CLR_CMAKE_TARGET_ARCH_RISCV64)
        +    add_definitions(-mtls-dialect=desc)
        endif()

        add_subdirectory(Bootstrap)
        ```
    * Remove global dynamic code including prolog and epilog.
    * Uncomment the following code and remove these comments.

    // TLS descriptor, see https://github.com/riscv-non-isa/riscv-elf-psabi-doc/blob/eb2b2962/riscv-elf.adoc#tls-descriptors
    auipc  a0, %tlsdesc_hi(\var)
    lw     t0, %tlsdesc_load_lo(\var)(a0)
    addi   a0, a0, %tlsdesc_add_lo(\var)
    jalr   t0, 0(t0), %tlsdesc_call(\var)
    add    \target, tp, a0
    .ifnc \ofs, 0
            add     \target, \target, \ofs
    .endif

    */
.endm

//-----------------------------------------------------------------------------
// The following group of macros assist in implementing prologs and epilogs for methods that set up TransitionFrame.
//
// PROLOG_WITH_TRANSITION_BLOCK should be called first in the method and comprises the entire prolog
// (i.e. don't modify SP after calling this). The locals must be 8 byte aligned.
//
// Stack layout:
//
// extra locals
// FloatCalleeSavedRegisters (fs0 - fs11) if pushCalleeSavedFloatRegs=1
// FloatArgumentRegisters (fa0 - fa7) if SaveFPRegs=1
// struct TransitionBlock
// {
//     CalleeSavedRegisters (fp, ra, s1 - s11, tp, gp)
//     padding
//     ArgumentRegisters (a0 - a7)
// }
// Stack arguments
//
// pushCalleeSavedFloatRegs - Optional parameter. If set to 1, the macro will also save
//                            the callee-saved floating point registers (fs0-fs11) to the stack.
//                            These registers are NOT restored by the EPILOG_WITH_TRANSITION_BLOCK variants.
//
.macro PROLOG_WITH_TRANSITION_BLOCK extraParameters = 0, extraLocals = 0, SaveFPRegs = 1, pushCalleeSavedFloatRegs = 0
    __PWTB_SaveFPArgs = \SaveFPRegs
    __PWTB_PushCalleeSavedFloatRegs = \pushCalleeSavedFloatRegs

    __PWTB_FloatCalleeSavedRegisters = \extraLocals

    // Note, stack (see __PWTB_StackAlloc variable) must be 16 byte aligned.
    .if ((__PWTB_FloatCalleeSavedRegisters % 16) != 0)
        __PWTB_FloatCalleeSavedRegisters = __PWTB_FloatCalleeSavedRegisters + 8
    .endif

    // If pushCalleeSavedFloatRegs is specified, reserve space for fs0-fs11 (12 registers * 8 bytes = 96 bytes)
    .if (__PWTB_PushCalleeSavedFloatRegs == 1)
        __PWTB_FloatArgumentRegisters = __PWTB_FloatCalleeSavedRegisters + 96
    .else
        __PWTB_FloatArgumentRegisters = __PWTB_FloatCalleeSavedRegisters
    .endif

    __PWTB_TransitionBlock = __PWTB_FloatArgumentRegisters

    .if (__PWTB_SaveFPArgs == 1)
        __PWTB_TransitionBlock = __PWTB_TransitionBlock + SIZEOF__FloatArgumentRegisters
    .endif


    __PWTB_CalleeSavedRegisters = __PWTB_TransitionBlock
    __PWTB_ArgumentRegisters = __PWTB_TransitionBlock + 15 * 8 + 8 // CalleeSavedRegisters + padding
    __PWTB_StackAlloc = __PWTB_ArgumentRegisters + 8 * 8

    PROLOG_STACK_ALLOC __PWTB_StackAlloc
    PROLOG_SAVE_REG_PAIR  fp, ra, __PWTB_CalleeSavedRegisters, 1

    SAVE_ARGUMENT_REGISTERS        sp, __PWTB_ArgumentRegisters

    SAVE_CALLEESAVED_REGISTERS     sp, __PWTB_CalleeSavedRegisters

    .if (__PWTB_SaveFPArgs == 1)
        SAVE_FLOAT_ARGUMENT_REGISTERS sp, __PWTB_FloatArgumentRegisters
    .endif

    // Save callee-saved floating point registers if requested
    .if (__PWTB_PushCalleeSavedFloatRegs == 1)
        fsd     fs0, (__PWTB_FloatCalleeSavedRegisters)(sp)
        fsd     fs1, (__PWTB_FloatCalleeSavedRegisters + 8)(sp)
        fsd     fs2, (__PWTB_FloatCalleeSavedRegisters + 16)(sp)
        fsd     fs3, (__PWTB_FloatCalleeSavedRegisters + 24)(sp)
        fsd     fs4, (__PWTB_FloatCalleeSavedRegisters + 32)(sp)
        fsd     fs5, (__PWTB_FloatCalleeSavedRegisters + 40)(sp)
        fsd     fs6, (__PWTB_FloatCalleeSavedRegisters + 48)(sp)
        fsd     fs7, (__PWTB_FloatCalleeSavedRegisters + 56)(sp)
        fsd     fs8, (__PWTB_FloatCalleeSavedRegisters + 64)(sp)
        fsd     fs9, (__PWTB_FloatCalleeSavedRegisters + 72)(sp)
        fsd     fs10, (__PWTB_FloatCalleeSavedRegisters + 80)(sp)
        fsd     fs11, (__PWTB_FloatCalleeSavedRegisters + 88)(sp)
    .endif

.endm

.macro EPILOG_WITH_TRANSITION_BLOCK_RETURN
    RESTORE_CALLEESAVED_REGISTERS sp, __PWTB_CalleeSavedRegisters

    EPILOG_RESTORE_REG_PAIR       fp, ra, __PWTB_CalleeSavedRegisters

    EPILOG_STACK_FREE             __PWTB_StackAlloc

    ret
.endm


//-----------------------------------------------------------------------------
// Provides a matching epilog to PROLOG_WITH_TRANSITION_BLOCK and ends by preparing for tail-calling.
// Since this is a tail call argument registers are restored.
//
.macro EPILOG_WITH_TRANSITION_BLOCK_TAILCALL
    .if (__PWTB_SaveFPArgs == 1)
        RESTORE_FLOAT_ARGUMENT_REGISTERS  sp, __PWTB_FloatArgumentRegisters
    .endif

    RESTORE_CALLEESAVED_REGISTERS     sp, __PWTB_CalleeSavedRegisters

    RESTORE_ARGUMENT_REGISTERS        sp, __PWTB_ArgumentRegisters

    EPILOG_RESTORE_REG_PAIR fp, ra, __PWTB_CalleeSavedRegisters

    EPILOG_STACK_FREE                 __PWTB_StackAlloc
.endm

#define PROBE_FRAME_SIZE 0xB0  // 4 * 8  for fixed part of PInvokeTransitionFrame (fp, ra, m_pThread, m_Flags) +
                               // 11 * 8 for callee saved registers +
                               // 1 * 8  for caller SP +
                               // 3 * 8  for int returns (a0, a1, a2) +
                               // 2 * 8  for FP returns (fa0, fa1) +
                               // 1 * 8  for alignment padding

// Frame of the GC suspension hijack targets. NativeAOT links it into the Thread as a PInvokeTransitionFrame
// described by BITMASK. CoreCLR's HijackArgs mirrors this layout.
.macro PUSH_PROBE_FRAME threadReg, trashReg, BITMASK

    # Define the method prologue, allocating enough stack space for the PInvokeTransitionFrame and saving
    # incoming register values into it.

    # First create PInvokeTransitionFrame
    PROLOG_SAVE_REG_PAIR_INDEXED  fp, ra, PROBE_FRAME_SIZE  # Push down stack pointer and store FP (s10) and RA (ra)

    # Slot at sp+0x10 is reserved for Thread *
    # Slot at sp+0x18 is reserved for bitmask of saved registers

    # Save callee-saved registers
    PROLOG_SAVE_REG_PAIR  s1, s2,  0x20
    PROLOG_SAVE_REG_PAIR  s3, s4,  0x30
    PROLOG_SAVE_REG_PAIR  s5, s6,  0x40
    PROLOG_SAVE_REG_PAIR  s7, s8,  0x50
    PROLOG_SAVE_REG_PAIR  s9, s10, 0x60
    PROLOG_SAVE_REG       s11,     0x70

    # Slot at sp+0x78 is reserved for caller sp

    # Save the integer return registers, a2 might contain an objectref (async continuation)
    sd  a0, 0x80(sp)
    sd  a1, 0x88(sp)
    sd  a2, 0x90(sp)

    # Save the FP return registers
    fsd  fa0, 0x98(sp)
    fsd  fa1, 0xa0(sp)
    # Slot at sp+0xa8 is alignment padding

    # Perform the rest of the PInvokeTransitionFrame initialization.
    sd  \threadReg, 0x10(sp)        # Thread * (unused by stackwalker)
    sd  \BITMASK, 0x18(sp)            # Save the register bitmask passed in by caller

    addi  \trashReg, sp, PROBE_FRAME_SIZE                                  # Recover value of caller's SP
    sd  \trashReg, 0x78(sp)                                                # Save caller's SP

.endm

// Define the prolog for removing the PInvokeTransitionFrame
.macro POP_PROBE_FRAME

    // Restore the integer return registers
    ld  a0, 0x80(sp)
    ld  a1, 0x88(sp)
    ld  a2, 0x90(sp)

    // Restore the FP return registers
    fld  fa0, 0x98(sp)
    fld  fa1, 0xa0(sp)

    // Restore callee saved registers
    EPILOG_RESTORE_REG_PAIR s1, s2,  0x20
    EPILOG_RESTORE_REG_PAIR s3, s4,  0x30
    EPILOG_RESTORE_REG_PAIR s5, s6,  0x40
    EPILOG_RESTORE_REG_PAIR s7, s8,  0x50
    EPILOG_RESTORE_REG_PAIR s9, s10, 0x60
    EPILOG_RESTORE_REG      s11,     0x70

    // Restore the frame pointer and return address
    EPILOG_RESTORE_REG_PAIR_INDEXED  fp, ra, PROBE_FRAME_SIZE
.endm
