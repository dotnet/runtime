// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

//
// Virtual unwinding of native frames with libunwind.
//

#include "common.h"

#define UNW_LOCAL_ONLY
#include <libunwind.h>

#if defined(__APPLE__) && defined(HOST_ARM64) && !defined(HAVE_UNW_AARCH64_X19)
// MacOS uses ARM64 instead of AARCH64 to describe these registers
// Create aliases to reuse more code
enum
{
    UNW_AARCH64_X19 = UNW_ARM64_X19,
    UNW_AARCH64_X20 = UNW_ARM64_X20,
    UNW_AARCH64_X21 = UNW_ARM64_X21,
    UNW_AARCH64_X22 = UNW_ARM64_X22,
    UNW_AARCH64_X23 = UNW_ARM64_X23,
    UNW_AARCH64_X24 = UNW_ARM64_X24,
    UNW_AARCH64_X25 = UNW_ARM64_X25,
    UNW_AARCH64_X26 = UNW_ARM64_X26,
    UNW_AARCH64_X27 = UNW_ARM64_X27,
    UNW_AARCH64_X28 = UNW_ARM64_X28,
    UNW_AARCH64_X29 = UNW_ARM64_X29,
    UNW_AARCH64_X30 = UNW_ARM64_X30,
    UNW_AARCH64_V8 = UNW_ARM64_D8,
    UNW_AARCH64_V9 = UNW_ARM64_D9,
    UNW_AARCH64_V10 = UNW_ARM64_D10,
    UNW_AARCH64_V11 = UNW_ARM64_D11,
    UNW_AARCH64_V12 = UNW_ARM64_D12,
    UNW_AARCH64_V13 = UNW_ARM64_D13,
    UNW_AARCH64_V14 = UNW_ARM64_D14,
    UNW_AARCH64_V15 = UNW_ARM64_D15,
    UNW_AARCH64_V16 = UNW_ARM64_D16,
    UNW_AARCH64_V17 = UNW_ARM64_D17,
    UNW_AARCH64_V18 = UNW_ARM64_D18,
    UNW_AARCH64_V19 = UNW_ARM64_D19,
    UNW_AARCH64_V20 = UNW_ARM64_D20,
    UNW_AARCH64_V21 = UNW_ARM64_D21,
    UNW_AARCH64_V22 = UNW_ARM64_D22,
    UNW_AARCH64_V23 = UNW_ARM64_D23,
    UNW_AARCH64_V24 = UNW_ARM64_D24,
    UNW_AARCH64_V25 = UNW_ARM64_D25,
    UNW_AARCH64_V26 = UNW_ARM64_D26,
    UNW_AARCH64_V27 = UNW_ARM64_D27,
    UNW_AARCH64_V28 = UNW_ARM64_D28,
    UNW_AARCH64_V29 = UNW_ARM64_D29,
    UNW_AARCH64_V30 = UNW_ARM64_D30,
    UNW_AARCH64_V31 = UNW_ARM64_D31
};
#endif // defined(__APPLE__) && defined(HOST_ARM64)


//----------------------------------------------------------------------
// Virtual Unwinding
//----------------------------------------------------------------------

#if UNWIND_CONTEXT_IS_UCONTEXT_T
#include <ucontext.h>
#include <unix/NativeContextRegs.h>

#if defined(HOST_AMD64)
#define ASSIGN_UNWIND_REGS \
    ASSIGN_REG(Rip)        \
    ASSIGN_REG(Rsp)        \
    ASSIGN_REG(Rbp)        \
    ASSIGN_REG(Rbx)        \
    ASSIGN_REG(R12)        \
    ASSIGN_REG(R13)        \
    ASSIGN_REG(R14)        \
    ASSIGN_REG(R15)
#elif defined(HOST_S390X)
#define ASSIGN_UNWIND_REGS \
    ASSIGN_REG(PSWAddr)    \
    ASSIGN_REG(R6)         \
    ASSIGN_REG(R7)         \
    ASSIGN_REG(R8)         \
    ASSIGN_REG(R9)         \
    ASSIGN_REG(R10)        \
    ASSIGN_REG(R11)        \
    ASSIGN_REG(R12)        \
    ASSIGN_REG(R13)        \
    ASSIGN_REG(R14)        \
    ASSIGN_REG(R15)
#elif defined(HOST_LOONGARCH64)
#define ASSIGN_UNWIND_REGS \
    ASSIGN_REG(Pc)         \
    ASSIGN_REG(Sp)         \
    ASSIGN_REG(Fp)         \
    ASSIGN_REG(Ra)         \
    ASSIGN_REG(S0)         \
    ASSIGN_REG(S1)         \
    ASSIGN_REG(S2)         \
    ASSIGN_REG(S3)         \
    ASSIGN_REG(S4)         \
    ASSIGN_REG(S5)         \
    ASSIGN_REG(S6)         \
    ASSIGN_REG(S7)         \
    ASSIGN_REG(S8)
#elif defined(HOST_RISCV64)

// https://github.com/riscv-non-isa/riscv-elf-psabi-doc/blob/2d865a2964fe06bfc569ab00c74e152b582ed764/riscv-cc.adoc

#define ASSIGN_UNWIND_REGS \
    ASSIGN_REG(Ra)         \
    ASSIGN_REG(Sp)         \
    ASSIGN_REG(Gp)         \
    ASSIGN_REG(Tp)         \
    ASSIGN_REG(Pc)         \
    ASSIGN_REG(Fp)         \
    ASSIGN_REG(S1)         \
    ASSIGN_REG(S2)         \
    ASSIGN_REG(S3)         \
    ASSIGN_REG(S4)         \
    ASSIGN_REG(S5)         \
    ASSIGN_REG(S6)         \
    ASSIGN_REG(S7)         \
    ASSIGN_REG(S8)         \
    ASSIGN_REG(S9)         \
    ASSIGN_REG(S10)        \
    ASSIGN_REG(S11)
#elif defined(HOST_POWERPC64)
#define ASSIGN_UNWIND_REGS \
    ASSIGN_REG(Nip)        \
    ASSIGN_REG(R14)        \
    ASSIGN_REG(R15)        \
    ASSIGN_REG(R16)        \
    ASSIGN_REG(R17)        \
    ASSIGN_REG(R18)        \
    ASSIGN_REG(R19)        \
    ASSIGN_REG(R20)        \
    ASSIGN_REG(R21)        \
    ASSIGN_REG(R22)        \
    ASSIGN_REG(R23)        \
    ASSIGN_REG(R24)        \
    ASSIGN_REG(R25)        \
    ASSIGN_REG(R26)        \
    ASSIGN_REG(R27)        \
    ASSIGN_REG(R28)        \
    ASSIGN_REG(R29)        \
    ASSIGN_REG(R30)        \
    ASSIGN_REG(R31)
#elif (defined(HOST_ARM64) && defined(TARGET_FREEBSD))
#define ASSIGN_UNWIND_REGS \
    ASSIGN_REG(X0) \
    ASSIGN_REG(X1) \
    ASSIGN_REG(X2) \
    ASSIGN_REG(X3) \
    ASSIGN_REG(X4) \
    ASSIGN_REG(X5) \
    ASSIGN_REG(X6) \
    ASSIGN_REG(X7) \
    ASSIGN_REG(X8) \
    ASSIGN_REG(X9) \
    ASSIGN_REG(X10) \
    ASSIGN_REG(X11) \
    ASSIGN_REG(X12) \
    ASSIGN_REG(X13) \
    ASSIGN_REG(X14) \
    ASSIGN_REG(X15) \
    ASSIGN_REG(X16) \
    ASSIGN_REG(X17) \
    ASSIGN_REG(X18) \
    ASSIGN_REG(X19) \
    ASSIGN_REG(X20) \
    ASSIGN_REG(X21) \
    ASSIGN_REG(X22) \
    ASSIGN_REG(X23) \
    ASSIGN_REG(X24) \
    ASSIGN_REG(X25) \
    ASSIGN_REG(X26) \
    ASSIGN_REG(X27) \
    ASSIGN_REG(X28) \
    ASSIGN_REG(Lr) \
    ASSIGN_REG(Sp) \
    ASSIGN_REG(Pc) \
    ASSIGN_REG(Fp) \
    ASSIGN_REG(Cpsr)
#else
#error unsupported architecture
#endif

static void WinContextToUnwindContext(CONTEXT *winContext, unw_context_t *unwContext)
{
#define ASSIGN_REG(reg) MCREG_##reg(unwContext->uc_mcontext) = winContext->reg;
    ASSIGN_UNWIND_REGS
#undef ASSIGN_REG
}
#else // UNWIND_CONTEXT_IS_UCONTEXT_T
static void WinContextToUnwindContext(CONTEXT *winContext, unw_context_t *unwContext)
{
#if defined(HOST_ARM)
    // Assuming that unw_set_reg() on cursor will point the cursor to the
    // supposed stack frame is dangerous for libunwind-arm in Linux.
    // It is because libunwind's unw_cursor_t has other data structure
    // initialized by unw_init_local(), which are not updated by
    // unw_set_reg().
    unwContext->regs[0] = 0;
    unwContext->regs[1] = 0;
    unwContext->regs[2] = 0;
    unwContext->regs[3] = 0;
    unwContext->regs[4] = winContext->R4;
    unwContext->regs[5] = winContext->R5;
    unwContext->regs[6] = winContext->R6;
    unwContext->regs[7] = winContext->R7;
    unwContext->regs[8] = winContext->R8;
    unwContext->regs[9] = winContext->R9;
    unwContext->regs[10] = winContext->R10;
    unwContext->regs[11] = winContext->R11;
    unwContext->regs[12] = 0;
    unwContext->regs[13] = winContext->Sp;
    unwContext->regs[14] = winContext->Lr;
    unwContext->regs[15] = winContext->Pc;
    for (int i = 0; i < 16; i++)
    {
        unwContext->fpregs[i] = winContext->D[i];
    }
#elif defined(HOST_ARM64) && !defined(__APPLE__)
    unwContext->uc_mcontext.pc       = winContext->Pc;
    unwContext->uc_mcontext.sp       = winContext->Sp;
    unwContext->uc_mcontext.regs[29] = winContext->Fp;
    unwContext->uc_mcontext.regs[30] = winContext->Lr;

    unwContext->uc_mcontext.regs[19] = winContext->X19;
    unwContext->uc_mcontext.regs[20] = winContext->X20;
    unwContext->uc_mcontext.regs[21] = winContext->X21;
    unwContext->uc_mcontext.regs[22] = winContext->X22;
    unwContext->uc_mcontext.regs[23] = winContext->X23;
    unwContext->uc_mcontext.regs[24] = winContext->X24;
    unwContext->uc_mcontext.regs[25] = winContext->X25;
    unwContext->uc_mcontext.regs[26] = winContext->X26;
    unwContext->uc_mcontext.regs[27] = winContext->X27;
    unwContext->uc_mcontext.regs[28] = winContext->X28;
    unw_fpsimd_context_t *fp = (unw_fpsimd_context_t *)&unwContext->uc_mcontext.__reserved;
    for (int i = 0; i < 32; i++)
    {
        *(NEON128*) &fp->vregs[i] = winContext->V[i];
    }
#endif
}

static void WinContextToUnwindCursor(CONTEXT *winContext, unw_cursor_t *cursor)
{
#if defined(HOST_AMD64)
    unw_set_reg(cursor, UNW_REG_IP, winContext->Rip);
    unw_set_reg(cursor, UNW_REG_SP, winContext->Rsp);
    unw_set_reg(cursor, UNW_X86_64_RBP, winContext->Rbp);
    unw_set_reg(cursor, UNW_X86_64_RBX, winContext->Rbx);
    unw_set_reg(cursor, UNW_X86_64_R12, winContext->R12);
    unw_set_reg(cursor, UNW_X86_64_R13, winContext->R13);
    unw_set_reg(cursor, UNW_X86_64_R14, winContext->R14);
    unw_set_reg(cursor, UNW_X86_64_R15, winContext->R15);
#elif defined(HOST_ARM64) && defined(__APPLE__)
    // unw_cursor_t is an opaque data structure on macOS
    // As noted in WinContextToUnwindContext this didn't work for Linux
    // TBD whether this will work for macOS.
    unw_set_reg(cursor, UNW_REG_IP, winContext->Pc);
    unw_set_reg(cursor, UNW_REG_SP, winContext->Sp);
    unw_set_reg(cursor, UNW_AARCH64_X29, winContext->Fp);
    unw_set_reg(cursor, UNW_AARCH64_X30, winContext->Lr);
    unw_set_reg(cursor, UNW_AARCH64_X19, winContext->X19);
    unw_set_reg(cursor, UNW_AARCH64_X20, winContext->X20);
    unw_set_reg(cursor, UNW_AARCH64_X21, winContext->X21);
    unw_set_reg(cursor, UNW_AARCH64_X22, winContext->X22);
    unw_set_reg(cursor, UNW_AARCH64_X23, winContext->X23);
    unw_set_reg(cursor, UNW_AARCH64_X24, winContext->X24);
    unw_set_reg(cursor, UNW_AARCH64_X25, winContext->X25);
    unw_set_reg(cursor, UNW_AARCH64_X26, winContext->X26);
    unw_set_reg(cursor, UNW_AARCH64_X27, winContext->X27);
    unw_set_reg(cursor, UNW_AARCH64_X28, winContext->X28);
    unw_set_fpreg(cursor, UNW_AARCH64_V8, *(unw_fpreg_t *)&winContext->V[8].Low);
    unw_set_fpreg(cursor, UNW_AARCH64_V9, *(unw_fpreg_t *)&winContext->V[9].Low);
    unw_set_fpreg(cursor, UNW_AARCH64_V10, *(unw_fpreg_t *)&winContext->V[10].Low);
    unw_set_fpreg(cursor, UNW_AARCH64_V11, *(unw_fpreg_t *)&winContext->V[11].Low);
    unw_set_fpreg(cursor, UNW_AARCH64_V12, *(unw_fpreg_t *)&winContext->V[12].Low);
    unw_set_fpreg(cursor, UNW_AARCH64_V13, *(unw_fpreg_t *)&winContext->V[13].Low);
    unw_set_fpreg(cursor, UNW_AARCH64_V14, *(unw_fpreg_t *)&winContext->V[14].Low);
    unw_set_fpreg(cursor, UNW_AARCH64_V15, *(unw_fpreg_t *)&winContext->V[15].Low);
    unw_set_fpreg(cursor, UNW_AARCH64_V16, *(unw_fpreg_t *)&winContext->V[16].Low);
    unw_set_fpreg(cursor, UNW_AARCH64_V17, *(unw_fpreg_t *)&winContext->V[17].Low);
    unw_set_fpreg(cursor, UNW_AARCH64_V18, *(unw_fpreg_t *)&winContext->V[18].Low);
    unw_set_fpreg(cursor, UNW_AARCH64_V19, *(unw_fpreg_t *)&winContext->V[19].Low);
    unw_set_fpreg(cursor, UNW_AARCH64_V20, *(unw_fpreg_t *)&winContext->V[20].Low);
    unw_set_fpreg(cursor, UNW_AARCH64_V21, *(unw_fpreg_t *)&winContext->V[21].Low);
    unw_set_fpreg(cursor, UNW_AARCH64_V22, *(unw_fpreg_t *)&winContext->V[22].Low);
    unw_set_fpreg(cursor, UNW_AARCH64_V23, *(unw_fpreg_t *)&winContext->V[23].Low);
    unw_set_fpreg(cursor, UNW_AARCH64_V24, *(unw_fpreg_t *)&winContext->V[24].Low);
    unw_set_fpreg(cursor, UNW_AARCH64_V25, *(unw_fpreg_t *)&winContext->V[25].Low);
    unw_set_fpreg(cursor, UNW_AARCH64_V26, *(unw_fpreg_t *)&winContext->V[26].Low);
    unw_set_fpreg(cursor, UNW_AARCH64_V27, *(unw_fpreg_t *)&winContext->V[27].Low);
    unw_set_fpreg(cursor, UNW_AARCH64_V28, *(unw_fpreg_t *)&winContext->V[28].Low);
    unw_set_fpreg(cursor, UNW_AARCH64_V29, *(unw_fpreg_t *)&winContext->V[29].Low);
    unw_set_fpreg(cursor, UNW_AARCH64_V30, *(unw_fpreg_t *)&winContext->V[30].Low);
    unw_set_fpreg(cursor, UNW_AARCH64_V31, *(unw_fpreg_t *)&winContext->V[31].Low);
#endif
}
#endif // UNWIND_CONTEXT_IS_UCONTEXT_T

static void UnwindContextToWinContext(unw_cursor_t *cursor, CONTEXT *winContext)
{
#if defined(HOST_AMD64)
    unw_get_reg(cursor, UNW_REG_IP, (unw_word_t *) &winContext->Rip);
    unw_get_reg(cursor, UNW_REG_SP, (unw_word_t *) &winContext->Rsp);
    unw_get_reg(cursor, UNW_X86_64_RBP, (unw_word_t *) &winContext->Rbp);
    unw_get_reg(cursor, UNW_X86_64_RBX, (unw_word_t *) &winContext->Rbx);
    unw_get_reg(cursor, UNW_X86_64_R12, (unw_word_t *) &winContext->R12);
    unw_get_reg(cursor, UNW_X86_64_R13, (unw_word_t *) &winContext->R13);
    unw_get_reg(cursor, UNW_X86_64_R14, (unw_word_t *) &winContext->R14);
    unw_get_reg(cursor, UNW_X86_64_R15, (unw_word_t *) &winContext->R15);
#elif defined(HOST_ARM)
    unw_get_reg(cursor, UNW_REG_SP, (unw_word_t *) &winContext->Sp);
    unw_get_reg(cursor, UNW_REG_IP, (unw_word_t *) &winContext->Pc);
    unw_get_reg(cursor, UNW_ARM_R14, (unw_word_t *) &winContext->Lr);
    unw_get_reg(cursor, UNW_ARM_R4, (unw_word_t *) &winContext->R4);
    unw_get_reg(cursor, UNW_ARM_R5, (unw_word_t *) &winContext->R5);
    unw_get_reg(cursor, UNW_ARM_R6, (unw_word_t *) &winContext->R6);
    unw_get_reg(cursor, UNW_ARM_R7, (unw_word_t *) &winContext->R7);
    unw_get_reg(cursor, UNW_ARM_R8, (unw_word_t *) &winContext->R8);
    unw_get_reg(cursor, UNW_ARM_R9, (unw_word_t *) &winContext->R9);
    unw_get_reg(cursor, UNW_ARM_R10, (unw_word_t *) &winContext->R10);
    unw_get_reg(cursor, UNW_ARM_R11, (unw_word_t *) &winContext->R11);
    unw_get_fpreg(cursor, UNW_ARM_D8, (unw_fpreg_t *)&winContext->D[8]);
    unw_get_fpreg(cursor, UNW_ARM_D9, (unw_fpreg_t *)&winContext->D[9]);
    unw_get_fpreg(cursor, UNW_ARM_D10, (unw_fpreg_t *)&winContext->D[10]);
    unw_get_fpreg(cursor, UNW_ARM_D11, (unw_fpreg_t *)&winContext->D[11]);
    unw_get_fpreg(cursor, UNW_ARM_D12, (unw_fpreg_t *)&winContext->D[12]);
    unw_get_fpreg(cursor, UNW_ARM_D13, (unw_fpreg_t *)&winContext->D[13]);
    unw_get_fpreg(cursor, UNW_ARM_D14, (unw_fpreg_t *)&winContext->D[14]);
    unw_get_fpreg(cursor, UNW_ARM_D15, (unw_fpreg_t *)&winContext->D[15]);
#elif defined(HOST_ARM64)
    unw_get_reg(cursor, UNW_REG_IP, (unw_word_t *) &winContext->Pc);
    unw_get_reg(cursor, UNW_REG_SP, (unw_word_t *) &winContext->Sp);
    unw_get_reg(cursor, UNW_AARCH64_X29, (unw_word_t *) &winContext->Fp);
    unw_get_reg(cursor, UNW_AARCH64_X30, (unw_word_t *) &winContext->Lr);
    unw_get_reg(cursor, UNW_AARCH64_X19, (unw_word_t *) &winContext->X19);
    unw_get_reg(cursor, UNW_AARCH64_X20, (unw_word_t *) &winContext->X20);
    unw_get_reg(cursor, UNW_AARCH64_X21, (unw_word_t *) &winContext->X21);
    unw_get_reg(cursor, UNW_AARCH64_X22, (unw_word_t *) &winContext->X22);
    unw_get_reg(cursor, UNW_AARCH64_X23, (unw_word_t *) &winContext->X23);
    unw_get_reg(cursor, UNW_AARCH64_X24, (unw_word_t *) &winContext->X24);
    unw_get_reg(cursor, UNW_AARCH64_X25, (unw_word_t *) &winContext->X25);
    unw_get_reg(cursor, UNW_AARCH64_X26, (unw_word_t *) &winContext->X26);
    unw_get_reg(cursor, UNW_AARCH64_X27, (unw_word_t *) &winContext->X27);
    unw_get_reg(cursor, UNW_AARCH64_X28, (unw_word_t *) &winContext->X28);
    unw_get_fpreg(cursor, UNW_AARCH64_V8, (unw_fpreg_t*)&winContext->V[8].Low);
    unw_get_fpreg(cursor, UNW_AARCH64_V9, (unw_fpreg_t*)&winContext->V[9].Low);
    unw_get_fpreg(cursor, UNW_AARCH64_V10, (unw_fpreg_t*)&winContext->V[10].Low);
    unw_get_fpreg(cursor, UNW_AARCH64_V11, (unw_fpreg_t*)&winContext->V[11].Low);
    unw_get_fpreg(cursor, UNW_AARCH64_V12, (unw_fpreg_t*)&winContext->V[12].Low);
    unw_get_fpreg(cursor, UNW_AARCH64_V13, (unw_fpreg_t*)&winContext->V[13].Low);
    unw_get_fpreg(cursor, UNW_AARCH64_V14, (unw_fpreg_t*)&winContext->V[14].Low);
    unw_get_fpreg(cursor, UNW_AARCH64_V15, (unw_fpreg_t*)&winContext->V[15].Low);
    unw_get_fpreg(cursor, UNW_AARCH64_V16, (unw_fpreg_t*)&winContext->V[16].Low);
    unw_get_fpreg(cursor, UNW_AARCH64_V17, (unw_fpreg_t*)&winContext->V[17].Low);
    unw_get_fpreg(cursor, UNW_AARCH64_V18, (unw_fpreg_t*)&winContext->V[18].Low);
    unw_get_fpreg(cursor, UNW_AARCH64_V19, (unw_fpreg_t*)&winContext->V[19].Low);
    unw_get_fpreg(cursor, UNW_AARCH64_V20, (unw_fpreg_t*)&winContext->V[20].Low);
    unw_get_fpreg(cursor, UNW_AARCH64_V21, (unw_fpreg_t*)&winContext->V[21].Low);
    unw_get_fpreg(cursor, UNW_AARCH64_V22, (unw_fpreg_t*)&winContext->V[22].Low);
    unw_get_fpreg(cursor, UNW_AARCH64_V23, (unw_fpreg_t*)&winContext->V[23].Low);
    unw_get_fpreg(cursor, UNW_AARCH64_V24, (unw_fpreg_t*)&winContext->V[24].Low);
    unw_get_fpreg(cursor, UNW_AARCH64_V25, (unw_fpreg_t*)&winContext->V[25].Low);
    unw_get_fpreg(cursor, UNW_AARCH64_V26, (unw_fpreg_t*)&winContext->V[26].Low);
    unw_get_fpreg(cursor, UNW_AARCH64_V27, (unw_fpreg_t*)&winContext->V[27].Low);
    unw_get_fpreg(cursor, UNW_AARCH64_V28, (unw_fpreg_t*)&winContext->V[28].Low);
    unw_get_fpreg(cursor, UNW_AARCH64_V29, (unw_fpreg_t*)&winContext->V[29].Low);
    unw_get_fpreg(cursor, UNW_AARCH64_V30, (unw_fpreg_t*)&winContext->V[30].Low);
    unw_get_fpreg(cursor, UNW_AARCH64_V31, (unw_fpreg_t*)&winContext->V[31].Low);

#if defined(__APPLE__) && defined(TARGET_ARM64)
    // Strip pointer authentication bits which seem to be leaking out of libunwind
    // Seems like ptrauth_strip() / __builtin_ptrauth_strip() should work, but currently
    // errors with "this target does not support pointer authentication"
    winContext->Pc = winContext->Pc & 0x7fffffffffffull;
#endif // defined(__APPLE__) && defined(TARGET_ARM64)
#elif defined(HOST_S390X)
    unw_get_reg(cursor, UNW_REG_SP, (unw_word_t *) &winContext->R15);
    unw_get_reg(cursor, UNW_REG_IP, (unw_word_t *) &winContext->PSWAddr);
    unw_get_reg(cursor, UNW_S390X_R6, (unw_word_t *) &winContext->R6);
    unw_get_reg(cursor, UNW_S390X_R7, (unw_word_t *) &winContext->R7);
    unw_get_reg(cursor, UNW_S390X_R8, (unw_word_t *) &winContext->R8);
    unw_get_reg(cursor, UNW_S390X_R9, (unw_word_t *) &winContext->R9);
    unw_get_reg(cursor, UNW_S390X_R10, (unw_word_t *) &winContext->R10);
    unw_get_reg(cursor, UNW_S390X_R11, (unw_word_t *) &winContext->R11);
    unw_get_reg(cursor, UNW_S390X_R12, (unw_word_t *) &winContext->R12);
    unw_get_reg(cursor, UNW_S390X_R13, (unw_word_t *) &winContext->R13);
    unw_get_reg(cursor, UNW_S390X_R14, (unw_word_t *) &winContext->R14);
#elif defined(HOST_LOONGARCH64)
    unw_get_reg(cursor, UNW_REG_IP, (unw_word_t *) &winContext->Pc);
    unw_get_reg(cursor, UNW_REG_SP, (unw_word_t *) &winContext->Sp);
    unw_get_reg(cursor, UNW_LOONGARCH64_R1, (unw_word_t *) &winContext->Ra);
    unw_get_reg(cursor, UNW_LOONGARCH64_R22, (unw_word_t *) &winContext->Fp);
    unw_get_reg(cursor, UNW_LOONGARCH64_R23, (unw_word_t *) &winContext->S0);
    unw_get_reg(cursor, UNW_LOONGARCH64_R24, (unw_word_t *) &winContext->S1);
    unw_get_reg(cursor, UNW_LOONGARCH64_R25, (unw_word_t *) &winContext->S2);
    unw_get_reg(cursor, UNW_LOONGARCH64_R26, (unw_word_t *) &winContext->S3);
    unw_get_reg(cursor, UNW_LOONGARCH64_R27, (unw_word_t *) &winContext->S4);
    unw_get_reg(cursor, UNW_LOONGARCH64_R28, (unw_word_t *) &winContext->S5);
    unw_get_reg(cursor, UNW_LOONGARCH64_R29, (unw_word_t *) &winContext->S6);
    unw_get_reg(cursor, UNW_LOONGARCH64_R30, (unw_word_t *) &winContext->S7);
    unw_get_reg(cursor, UNW_LOONGARCH64_R31, (unw_word_t *) &winContext->S8);
#elif defined(HOST_RISCV64)
    // https://github.com/riscv-non-isa/riscv-elf-psabi-doc/blob/2d865a2964fe06bfc569ab00c74e152b582ed764/riscv-cc.adoc

    unw_get_reg(cursor, UNW_REG_IP, (unw_word_t *) &winContext->Pc);
    unw_get_reg(cursor, UNW_REG_SP, (unw_word_t *) &winContext->Sp);
    unw_get_reg(cursor, UNW_RISCV_X1, (unw_word_t *) &winContext->Ra);
    unw_get_reg(cursor, UNW_RISCV_X3, (unw_word_t *) &winContext->Gp);
    unw_get_reg(cursor, UNW_RISCV_X4, (unw_word_t *) &winContext->Tp);
    unw_get_reg(cursor, UNW_RISCV_X8, (unw_word_t *) &winContext->Fp);
    unw_get_reg(cursor, UNW_RISCV_X9, (unw_word_t *) &winContext->S1);
    unw_get_reg(cursor, UNW_RISCV_X18, (unw_word_t *) &winContext->S2);
    unw_get_reg(cursor, UNW_RISCV_X19, (unw_word_t *) &winContext->S3);
    unw_get_reg(cursor, UNW_RISCV_X20, (unw_word_t *) &winContext->S4);
    unw_get_reg(cursor, UNW_RISCV_X21, (unw_word_t *) &winContext->S5);
    unw_get_reg(cursor, UNW_RISCV_X22, (unw_word_t *) &winContext->S6);
    unw_get_reg(cursor, UNW_RISCV_X23, (unw_word_t *) &winContext->S7);
    unw_get_reg(cursor, UNW_RISCV_X24, (unw_word_t *) &winContext->S8);
    unw_get_reg(cursor, UNW_RISCV_X25, (unw_word_t *) &winContext->S9);
    unw_get_reg(cursor, UNW_RISCV_X26, (unw_word_t *) &winContext->S10);
    unw_get_reg(cursor, UNW_RISCV_X27, (unw_word_t *) &winContext->S11);
#elif defined(HOST_POWERPC64)
    unw_get_reg(cursor, UNW_REG_SP, (unw_word_t *) &winContext->R31);
    unw_get_reg(cursor, UNW_REG_IP, (unw_word_t *) &winContext->Nip);
    unw_get_reg(cursor, UNW_PPC64_R14, (unw_word_t *) &winContext->R14);
    unw_get_reg(cursor, UNW_PPC64_R15, (unw_word_t *) &winContext->R15);
    unw_get_reg(cursor, UNW_PPC64_R16, (unw_word_t *) &winContext->R16);
    unw_get_reg(cursor, UNW_PPC64_R17, (unw_word_t *) &winContext->R17);
    unw_get_reg(cursor, UNW_PPC64_R18, (unw_word_t *) &winContext->R18);
    unw_get_reg(cursor, UNW_PPC64_R19, (unw_word_t *) &winContext->R19);
    unw_get_reg(cursor, UNW_PPC64_R20, (unw_word_t *) &winContext->R20);
    unw_get_reg(cursor, UNW_PPC64_R21, (unw_word_t *) &winContext->R21);
    unw_get_reg(cursor, UNW_PPC64_R22, (unw_word_t *) &winContext->R22);
    unw_get_reg(cursor, UNW_PPC64_R23, (unw_word_t *) &winContext->R23);
    unw_get_reg(cursor, UNW_PPC64_R24, (unw_word_t *) &winContext->R24);
    unw_get_reg(cursor, UNW_PPC64_R25, (unw_word_t *) &winContext->R25);
    unw_get_reg(cursor, UNW_PPC64_R26, (unw_word_t *) &winContext->R26);
    unw_get_reg(cursor, UNW_PPC64_R27, (unw_word_t *) &winContext->R27);
    unw_get_reg(cursor, UNW_PPC64_R28, (unw_word_t *) &winContext->R28);
    unw_get_reg(cursor, UNW_PPC64_R29, (unw_word_t *) &winContext->R29);
    unw_get_reg(cursor, UNW_PPC64_R30, (unw_word_t *) &winContext->R30);
#elif defined(HOST_WASMARCH)
    _ASSERTE(!"UnwindContextToWinContext not implemented for WASM");
#else
#error unsupported architecture
#endif
}

//----------------------------------------------------------------------
// VirtualUnwindNativeFrame
//----------------------------------------------------------------------

BOOL VirtualUnwindNativeFrame(CONTEXT *context)
{
    int st;
    unw_context_t unwContext;
    unw_cursor_t cursor;

    // libunwind can't cross the trampolines of the hardware exception and activation
    // signal handlers on some systems, so skip them first.
    if (PAL_UnwindSignalHandlerFrame(context))
    {
        return TRUE;
    }

    PCODE curPc = GetIP(context);

    if ((context->ContextFlags & CONTEXT_EXCEPTION_ACTIVE) != 0)
    {
        // The current frame is a source of hardware exception. Due to the fact that
        // we use the low level unwinder to unwind just one frame a time, the
        // unwinder doesn't have the signal_frame flag set. So it doesn't
        // know that it should not decrement the PC before looking up the unwind info.
        // So we compensate it by incrementing the PC before passing it to the unwinder.
        // Without it, the unwinder would not find unwind info if the hardware exception
        // happened in the first instruction of a function.
        SetIP(context, (PCODE)curPc + 1);
    }
#ifndef UNW_VERSION // This is LLVM libunwind
    else
    {
        // LLVM libunwind doesn't move the current PC back by one when unwinding from
        // a non-hardware exception frame, unlike the HP libunwind implementation.
        // So we compensate it here to have consistent behavior across all platforms.
        // That allows proper unwinding in case a function ends with a call and the
        // address after the call doesn't belong to the same function as the call.
        SetIP(context, (PCODE)curPc - 1);
    }
#endif // !UNW_VERSION

#if !UNWIND_CONTEXT_IS_UCONTEXT_T
// The unw_getcontext is defined in the libunwind headers for ARM as inline assembly with
// stmia instruction storing SP and PC, which clang complains about as deprecated.
// However, it is required for atomic restoration of the context, so disable that warning.
#if defined(__llvm__) && defined(TARGET_ARM)
#pragma clang diagnostic push
#pragma clang diagnostic ignored "-Winline-asm"
#endif
    st = unw_getcontext(&unwContext);
#if defined(__llvm__) && defined(TARGET_ARM)
#pragma clang diagnostic pop
#endif

    if (st < 0)
    {
        return FALSE;
    }
#endif

    WinContextToUnwindContext(context, &unwContext);

    st = unw_init_local(&cursor, &unwContext);
    if (st < 0)
    {
        return FALSE;
    }

#if !UNWIND_CONTEXT_IS_UCONTEXT_T
    // Set the unwind context to the specified windows context
    WinContextToUnwindCursor(context, &cursor);
#endif

    st = unw_step(&cursor);
    if (st == -UNW_ESTOPUNWIND)
    {
        st = 0;
    }
    else if (st < 0)
    {
        return FALSE;
    }

    // Check if the frame we have unwound to is a frame that caused
    // synchronous signal, like a hardware exception and record it
    // in the context flags.
    if ((st != 0) && (unw_is_signal_frame(&cursor) > 0))
    {
        context->ContextFlags |= CONTEXT_EXCEPTION_ACTIVE;
#if defined(CONTEXT_UNWOUND_TO_CALL)
        context->ContextFlags &= ~CONTEXT_UNWOUND_TO_CALL;
#endif // CONTEXT_UNWOUND_TO_CALL
    }
    else
    {
        context->ContextFlags &= ~CONTEXT_EXCEPTION_ACTIVE;
#if defined(CONTEXT_UNWOUND_TO_CALL)
        context->ContextFlags |= CONTEXT_UNWOUND_TO_CALL;
#endif // CONTEXT_UNWOUND_TO_CALL
    }

    // Update the passed in windows context to reflect the unwind
    //
    UnwindContextToWinContext(&cursor, context);

    // On some OSes / architectures if it unwound all the way to _start
    // (__libc_start_main on arm64 Linux with glibc older than 2.27).
    // >= 0 is returned from the step, but $pc will stay the same.
    // So we detect that here and set the $pc to NULL in that case.
    // This is the default behavior of the libunwind on x64 Linux.
    //
    if (st >= 0 && GetIP(context) == curPc)
    {
        SetIP(context, (PCODE)0);
    }

    return TRUE;
}
