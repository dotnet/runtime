// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

/*XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX
XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX
XX                                                                           XX
XX                              UnwindInfo                                   XX
XX                                                                           XX
XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX
XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX
*/

#include "jitpch.h"
#ifdef _MSC_VER
#pragma hdrstop
#endif

#if defined(TARGET_AMD64)
#ifdef UNIX_AMD64_ABI
short Compiler::mapRegNumToDwarfReg(regNumber reg)
{
    short dwarfReg = DWARF_REG_ILLEGAL;

    switch (reg)
    {
        case REG_RAX:
            dwarfReg = 0;
            break;
        case REG_RCX:
            dwarfReg = 2;
            break;
        case REG_RDX:
            dwarfReg = 1;
            break;
        case REG_RBX:
            dwarfReg = 3;
            break;
        case REG_RSP:
            dwarfReg = 7;
            break;
        case REG_RBP:
            dwarfReg = 6;
            break;
        case REG_RSI:
            dwarfReg = 4;
            break;
        case REG_RDI:
            dwarfReg = 5;
            break;
        case REG_R8:
            dwarfReg = 8;
            break;
        case REG_R9:
            dwarfReg = 9;
            break;
        case REG_R10:
            dwarfReg = 10;
            break;
        case REG_R11:
            dwarfReg = 11;
            break;
        case REG_R12:
            dwarfReg = 12;
            break;
        case REG_R13:
            dwarfReg = 13;
            break;
        case REG_R14:
            dwarfReg = 14;
            break;
        case REG_R15:
            dwarfReg = 15;
            break;
        case REG_R16:
            dwarfReg = 130;
            break;
        case REG_R17:
            dwarfReg = 131;
            break;
        case REG_R18:
            dwarfReg = 132;
            break;
        case REG_R19:
            dwarfReg = 133;
            break;
        case REG_R20:
            dwarfReg = 134;
            break;
        case REG_R21:
            dwarfReg = 135;
            break;
        case REG_R22:
            dwarfReg = 136;
            break;
        case REG_R23:
            dwarfReg = 137;
            break;
        case REG_R24:
            dwarfReg = 138;
            break;
        case REG_R25:
            dwarfReg = 139;
            break;
        case REG_R26:
            dwarfReg = 140;
            break;
        case REG_R27:
            dwarfReg = 141;
            break;
        case REG_R28:
            dwarfReg = 142;
            break;
        case REG_R29:
            dwarfReg = 143;
            break;
        case REG_R30:
            dwarfReg = 144;
            break;
        case REG_R31:
            dwarfReg = 145;
            break;
        default:
            noway_assert(!"unexpected REG_NUM");
    }

    return dwarfReg;
}

#endif // UNIX_AMD64_ABI

//------------------------------------------------------------------------
// Compiler::unwindBegProlog: Initialize the unwind info data structures.
// Called at the beginning of main function or funclet prolog generation.
//
void Compiler::unwindBegProlog()
{
    assert(!compGeneratingUnwindProlog);
    compGeneratingUnwindProlog = true;
#ifdef UNIX_AMD64_ABI
    if (generateCFIUnwindCodes())
    {
        unwindBegPrologCFI();
    }
    else
#endif // UNIX_AMD64_ABI
    {
        unwindBegPrologWindows();

        if (unwindV3Enabled())
        {
            unwindBegPrologV3();
        }
    }
}

void Compiler::unwindBegPrologWindows()
{
    assert(GetEmitter()->emitGeneratingPrologOrFuncletProlog());

    FuncInfoDsc* func = funCurrentFunc();

    // There is only one prolog for a function/funclet, and it comes first. So now is
    // a good time to initialize all the unwind data structures.

    unwindGetFuncLocations(func, true, &func->startLoc, &func->endLoc);

    if (fgFirstColdBlock != nullptr)
    {
        unwindGetFuncLocations(func, false, &func->coldStartLoc, &func->coldEndLoc);
    }

    func->unwindCodeSlot                  = sizeof(func->unwindCodes);
    func->unwindHeader.Version            = 1;
    func->unwindHeader.Flags              = 0;
    func->unwindHeader.CountOfUnwindCodes = 0;
    func->unwindHeader.FrameRegister      = 0;
    func->unwindHeader.FrameOffset        = 0;
}

//------------------------------------------------------------------------
// Compiler::unwindEndProlog: Called at the end of main function or funclet
// prolog generation to indicate there is no more unwind information for this prolog.
//
void Compiler::unwindEndProlog()
{
    assert(GetEmitter()->emitGeneratingPrologOrFuncletProlog());
    assert(compGeneratingUnwindProlog);
    compGeneratingUnwindProlog = false;
}

//------------------------------------------------------------------------
// Compiler::unwindBegEpilog: Called at the beginning of main function or funclet
// epilog generation, before any epilog instruction is emitted.
//
void Compiler::unwindBegEpilog()
{
    assert(GetEmitter()->emitGeneratingEpilogOrFuncletEpilog());
    assert(!compGeneratingUnwindEpilog);
    compGeneratingUnwindEpilog = true;

    if (unwindV3Enabled())
    {
        unwindBegEpilogV3();
    }
}

//------------------------------------------------------------------------
// Compiler::unwindEndEpilog: Called at the end of main function or funclet
// epilog generation, after the instruction that ends the epilog (a ret or
// a jmp) is emitted.
//
void Compiler::unwindEndEpilog()
{
    assert(GetEmitter()->emitGeneratingEpilogOrFuncletEpilog());
    assert(compGeneratingUnwindEpilog);

    if (unwindV3Enabled())
    {
        unwindEndEpilogV3();
    }

    compGeneratingUnwindEpilog = false;
}

//------------------------------------------------------------------------
// Epilog instructions.
//
// V1 does not describe AMD64 epilogs, and neither does CFI, so these record only Unwind
// Information V3. Like the prolog functions above, each is called after the instruction it
// describes is emitted.
//

//------------------------------------------------------------------------
// Compiler::unwindPop: Record a pop of a register.
//
// Arguments:
//    reg - The register being popped.
//
void Compiler::unwindPop(regNumber reg)
{
    assert(GetEmitter()->emitGeneratingEpilogOrFuncletEpilog());

    if (unwindV3Enabled())
    {
        unwindPopV3(reg);
    }
}

//------------------------------------------------------------------------
// Compiler::unwindPop2: Record a pop of 2 registers simultaneously (POP2).
//
// Arguments:
//    reg1 - The first register being popped, from [rsp].
//    reg2 - The second register being popped, from [rsp + 8].
//
void Compiler::unwindPop2(regNumber reg1, regNumber reg2)
{
    assert(GetEmitter()->emitGeneratingEpilogOrFuncletEpilog());

    if (unwindV3Enabled())
    {
        unwindPop2V3(reg1, reg2);
    }
}

//------------------------------------------------------------------------
// Compiler::unwindDeallocStack: Record a stack frame deallocation (add sp, X).
//
// Arguments:
//    size - The size of the deallocation (the amount added to the stack pointer).
//
void Compiler::unwindDeallocStack(unsigned size)
{
    assert(GetEmitter()->emitGeneratingEpilogOrFuncletEpilog());

    if (unwindV3Enabled())
    {
        unwindDeallocStackV3(size);
    }
}

//------------------------------------------------------------------------
// Compiler::unwindSetSPFromFrameReg: Record the restore of the stack pointer from the frame
// register, which also deallocates the local frame.
//
// Arguments:
//    reg       - The frame register.
//    offset    - The offset passed to unwindSetFrameReg in the prolog.
//    frameSize - The local frame size passed to unwindAllocStack in the prolog, or 0.
//
void Compiler::unwindSetSPFromFrameReg(regNumber reg, unsigned offset, unsigned frameSize)
{
    assert(GetEmitter()->emitGeneratingEpilogOrFuncletEpilog());

    if (unwindV3Enabled())
    {
        unwindSetSPFromFrameRegV3(reg, offset, frameSize);
    }
}

//------------------------------------------------------------------------
// Compiler::unwindRestoreReg: Record the reload of a register saved by unwindSaveReg.
//
// Arguments:
//    reg    - The register being reloaded.
//    offset - The offset passed to unwindSaveReg in the prolog.
//
void Compiler::unwindRestoreReg(regNumber reg, unsigned offset)
{
    assert(GetEmitter()->emitGeneratingEpilogOrFuncletEpilog());

    if (unwindV3Enabled())
    {
        unwindRestoreRegV3(reg, offset);
    }
}

//------------------------------------------------------------------------
// Compiler::unwindPush: Record a push/save of a register.
//
// Arguments:
//    reg - The register being pushed/saved.
//
void Compiler::unwindPush(regNumber reg)
{
#ifdef UNIX_AMD64_ABI
    if (generateCFIUnwindCodes())
    {
        unwindPushPopCFI(reg);
    }
    else
#endif // UNIX_AMD64_ABI
    {
        unwindPushWindows(reg);

        if (unwindV3Enabled())
        {
            unwindPushV3(reg);
        }
    }
}

//------------------------------------------------------------------------
// Compiler::unwindPush2Windows: Record  push/save of 2 registers simultaneously.
//
// Arguments:
//    reg1 - The first register being pushed/saved.
//    reg2 - The second register being pushed/saved.
//
void Compiler::unwindPush2(regNumber reg1, regNumber reg2)
{
#ifdef UNIX_AMD64_ABI
    if (generateCFIUnwindCodes())
    {
        unwindPush2Pop2CFI(reg1, reg2);
    }
    else
#endif // UNIX_AMD64_ABI
    {
        unwindPush2Windows(reg1, reg2);

        if (unwindV3Enabled())
        {
            unwindPush2V3(reg1, reg2);
        }
    }
}

void Compiler::unwindPushWindows(regNumber reg)
{
    assert(GetEmitter()->emitGeneratingPrologOrFuncletProlog());

    FuncInfoDsc* func = funCurrentFunc();

    assert(func->unwindHeader.Version == 1);            // Can't call this before unwindBegProlog
    assert(func->unwindHeader.CountOfUnwindCodes == 0); // Can't call this after unwindReserve
    assert(func->unwindCodeSlot > sizeof(UNWIND_CODE));
    UNWIND_CODE* code     = (UNWIND_CODE*)&func->unwindCodes[func->unwindCodeSlot -= sizeof(UNWIND_CODE)];
    unsigned int cbProlog = unwindGetCurrentOffset(func);
    noway_assert((BYTE)cbProlog == cbProlog);
    code->CodeOffset = (BYTE)cbProlog;

    if ((RBM_CALLEE_SAVED & genRegMask(reg))
#if ETW_EBP_FRAMED
        // In case of ETW_EBP_FRAMED defined the REG_FPBASE (RBP)
        // is excluded from the callee-save register list.
        // Make sure the register gets PUSH unwind info in this case,
        // since it is pushed as a frame register.
        || (reg == REG_FPBASE)
#endif // ETW_EBP_FRAMED
    )
    {
        code->UnwindOp = UWOP_PUSH_NONVOL;
        code->OpInfo   = (BYTE)reg;
    }
    else
    {
        // Push of a volatile register is just a small stack allocation
        code->UnwindOp = UWOP_ALLOC_SMALL;
        code->OpInfo   = 0;
    }
}

//------------------------------------------------------------------------
// Compiler::unwindPush2Windows: Record  push/save of 2 registers simultaneously in windows OS.
//
// Arguments:
//    reg1 - The first register being pushed/saved.
//    reg2 - The second register being pushed/saved.
//
void Compiler::unwindPush2Windows(regNumber reg1, regNumber reg2)
{
    // ToDo: This is a placeholder till Windows OS has unwind support for push2/pop2.
    unwindPushWindows(reg1);
    unwindPushWindows(reg2);
}

#ifdef UNIX_AMD64_ABI
#endif // UNIX_AMD64_ABI

//------------------------------------------------------------------------
// Compiler::unwindAllocStack: Record a stack frame allocation (sub sp, X).
//
// Arguments:
//    size - The size of the stack frame allocation (the amount subtracted from the stack pointer).
//
void Compiler::unwindAllocStack(unsigned size)
{
#ifdef UNIX_AMD64_ABI
    if (generateCFIUnwindCodes())
    {
        unwindAllocStackCFI(size);
    }
    else
#endif // UNIX_AMD64_ABI
    {
        unwindAllocStackWindows(size);

        if (unwindV3Enabled())
        {
            unwindAllocStackV3(size);
        }
    }
}

void Compiler::unwindAllocStackWindows(unsigned size)
{
    assert(GetEmitter()->emitGeneratingPrologOrFuncletProlog());

    FuncInfoDsc* func = funCurrentFunc();

    assert(func->unwindHeader.Version == 1);            // Can't call this before unwindBegProlog
    assert(func->unwindHeader.CountOfUnwindCodes == 0); // Can't call this after unwindReserve
    assert(size % 8 == 0);                              // Stack size is *always* 8 byte aligned
    UNWIND_CODE* code;
    if (size <= 128)
    {
        assert(func->unwindCodeSlot > sizeof(UNWIND_CODE));
        code           = (UNWIND_CODE*)&func->unwindCodes[func->unwindCodeSlot -= sizeof(UNWIND_CODE)];
        code->UnwindOp = UWOP_ALLOC_SMALL;
        code->OpInfo   = (size - 8) / 8;
    }
    else if (size <= 0x7FFF8)
    {
        assert(func->unwindCodeSlot > (sizeof(UNWIND_CODE) + sizeof(USHORT)));
        USHORT* codedSize = (USHORT*)&func->unwindCodes[func->unwindCodeSlot -= sizeof(USHORT)];
        *codedSize        = (USHORT)(size / 8);
        code              = (UNWIND_CODE*)&func->unwindCodes[func->unwindCodeSlot -= sizeof(UNWIND_CODE)];
        code->UnwindOp    = UWOP_ALLOC_LARGE;
        code->OpInfo      = 0;
    }
    else
    {
        assert(func->unwindCodeSlot > (sizeof(UNWIND_CODE) + sizeof(ULONG)));
        ULONG* codedSize = (ULONG*)&func->unwindCodes[func->unwindCodeSlot -= sizeof(ULONG)];
        *codedSize       = size;
        code             = (UNWIND_CODE*)&func->unwindCodes[func->unwindCodeSlot -= sizeof(UNWIND_CODE)];
        code->UnwindOp   = UWOP_ALLOC_LARGE;
        code->OpInfo     = 1;
    }
    unsigned int cbProlog = unwindGetCurrentOffset(func);
    noway_assert((BYTE)cbProlog == cbProlog);
    code->CodeOffset = (BYTE)cbProlog;
}

//------------------------------------------------------------------------
// Compiler::unwindSetFrameReg: Record a frame register.
//
// Arguments:
//    reg    - The register being set as the frame register.
//    offset - The offset from the current stack pointer that the frame pointer will point at.
//
void Compiler::unwindSetFrameReg(regNumber reg, unsigned offset)
{
#ifdef UNIX_AMD64_ABI
    if (generateCFIUnwindCodes())
    {
        unwindSetFrameRegCFI(reg, offset);
    }
    else
#endif // UNIX_AMD64_ABI
    {
        unwindSetFrameRegWindows(reg, offset);

        if (unwindV3Enabled())
        {
            unwindSetFrameRegV3(reg, offset);
        }
    }
}

void Compiler::unwindSetFrameRegWindows(regNumber reg, unsigned offset)
{
    assert(GetEmitter()->emitGeneratingPrologOrFuncletProlog());

    FuncInfoDsc* func = funCurrentFunc();

    assert(func->unwindHeader.Version == 1);            // Can't call this before unwindBegProlog
    assert(func->unwindHeader.CountOfUnwindCodes == 0); // Can't call this after unwindReserve
    unsigned int cbProlog = unwindGetCurrentOffset(func);
    noway_assert((BYTE)cbProlog == cbProlog);

    func->unwindHeader.FrameRegister = (BYTE)reg;

#ifdef UNIX_AMD64_ABI
    if (offset > 240)
    {
        // On Unix only, we have a CLR-only extension to the AMD64 unwind codes: UWOP_SET_FPREG_LARGE.
        // It has a 32-bit offset (scaled). You must set UNWIND_INFO.FrameOffset to 15. The 32-bit
        // offset follows in 2 UNWIND_CODE fields.

        assert(func->unwindCodeSlot > (sizeof(UNWIND_CODE) + sizeof(ULONG)));
        ULONG* codedSize = (ULONG*)&func->unwindCodes[func->unwindCodeSlot -= sizeof(ULONG)];
        assert(offset % 16 == 0);
        *codedSize = offset / 16;

        UNWIND_CODE* code              = (UNWIND_CODE*)&func->unwindCodes[func->unwindCodeSlot -= sizeof(UNWIND_CODE)];
        code->CodeOffset               = (BYTE)cbProlog;
        code->OpInfo                   = 0;
        code->UnwindOp                 = UWOP_SET_FPREG_LARGE;
        func->unwindHeader.FrameOffset = 15;
    }
    else
#endif // UNIX_AMD64_ABI
    {
        assert(func->unwindCodeSlot > sizeof(UNWIND_CODE));
        UNWIND_CODE* code = (UNWIND_CODE*)&func->unwindCodes[func->unwindCodeSlot -= sizeof(UNWIND_CODE)];
        code->CodeOffset  = (BYTE)cbProlog;
        code->OpInfo      = 0;
        code->UnwindOp    = UWOP_SET_FPREG;
        assert(offset <= 240);
        assert(offset % 16 == 0);
        func->unwindHeader.FrameOffset = offset / 16;
    }
}

//------------------------------------------------------------------------
// Compiler::unwindSaveReg: Record a register save.
//
// Arguments:
//    reg    - The register being saved.
//    offset - The offset from the current stack pointer where the register is being saved.
//
void Compiler::unwindSaveReg(regNumber reg, unsigned offset)
{
#ifdef UNIX_AMD64_ABI
    if (generateCFIUnwindCodes())
    {
        unwindSaveRegCFI(reg, offset);
    }
    else
#endif // UNIX_AMD64_ABI
    {
        unwindSaveRegWindows(reg, offset);

        if (unwindV3Enabled())
        {
            unwindSaveRegV3(reg, offset);
        }
    }
}

void Compiler::unwindSaveRegWindows(regNumber reg, unsigned offset)
{
    assert(GetEmitter()->emitGeneratingPrologOrFuncletProlog());

    FuncInfoDsc* func = funCurrentFunc();

    assert(func->unwindHeader.Version == 1);            // Can't call this before unwindBegProlog
    assert(func->unwindHeader.CountOfUnwindCodes == 0); // Can't call this after unwindReserve
    if (RBM_CALLEE_SAVED & genRegMask(reg))
    {
        UNWIND_CODE* code;
        if (offset < 0x80000)
        {
            assert(func->unwindCodeSlot > (sizeof(UNWIND_CODE) + sizeof(USHORT)));
            USHORT* codedSize = (USHORT*)&func->unwindCodes[func->unwindCodeSlot -= sizeof(USHORT)];
            code              = (UNWIND_CODE*)&func->unwindCodes[func->unwindCodeSlot -= sizeof(UNWIND_CODE)];

            // As per AMD64 ABI, if saving entire xmm reg, then offset need to be scaled by 16.
            if (genIsValidFloatReg(reg))
            {
                *codedSize     = (USHORT)(offset / 16);
                code->UnwindOp = UWOP_SAVE_XMM128;
            }
            else
            {
                *codedSize     = (USHORT)(offset / 8);
                code->UnwindOp = UWOP_SAVE_NONVOL;
            }
        }
        else
        {
            assert(func->unwindCodeSlot > (sizeof(UNWIND_CODE) + sizeof(ULONG)));
            ULONG* codedSize = (ULONG*)&func->unwindCodes[func->unwindCodeSlot -= sizeof(ULONG)];
            *codedSize       = offset;
            code             = (UNWIND_CODE*)&func->unwindCodes[func->unwindCodeSlot -= sizeof(UNWIND_CODE)];
            code->UnwindOp   = (genIsValidFloatReg(reg)) ? UWOP_SAVE_XMM128_FAR : UWOP_SAVE_NONVOL_FAR;
        }
        unsigned unwindRegNum;
        if (genIsValidFloatReg(reg))
        {
            unwindRegNum = reg - XMMBASE;
        }
        else
        {
            assert(genIsValidIntReg(reg));
            unwindRegNum = reg;
        }
        // We only add unwind codes for non-volatile registers and for x86/x64,
        // the max registers index for a non-volatile register is 15.
        assert(unwindRegNum <= 15);
        code->OpInfo = (UCHAR)unwindRegNum;
        assert((unsigned)code->OpInfo == unwindRegNum);

        unsigned int cbProlog = unwindGetCurrentOffset(func);
        noway_assert((BYTE)cbProlog == cbProlog);
        code->CodeOffset = (BYTE)cbProlog;
    }
}

//------------------------------------------------------------------------
// Unwind Information V3 prolog encoding.
//
// These mirror the unwind*Windows functions above, encoding the same prolog operations as V3
// winding operation descriptors (WODs, see win64unwind.h). The unwind* functions above call them
// after the V1 ones, when unwindV3Enabled returns true. Two differences from V1:
//
//   * A V3 IP offset is the offset of the instruction that performs the operation, where V1's
//     CodeOffset is the offset of the instruction after it. Like the V1 functions, these are
//     called after the instruction is emitted, so unwindGetLastInsOffsetV3 finds where it starts.
//   * V3 can describe PUSH2 and the APX registers R16-R31, which V1 cannot.
//
// Limits. A prolog holds at most UNWIND_INFO_V3_MAX_OPS (31) WODs. The JIT emits at most 22: 10
// integer callee-saves, XMM6-XMM15, the stack allocation and WOD_SET_FPREG. An OSR prolog emits at
// most 24: it never reports a frame register, but adds allocations for the Tier0 frame, the fake
// call slot and the frame chain link.
//
// UNW_FLAG_LARGE widens SizeOfProlog and the prolog IP offsets from 8 to 16 bits, so it is needed
// only if a prolog exceeds 255 bytes. The prolog contains at most:
//
//   * stack allocation: 7 bytes
//   * 10 integer callee-saves: 30 bytes (3 bytes per register, as PUSH2 or a PPX push)
//   * 10 XMM callee-saves: 90 bytes (10 movaps with disp32)
//   * frame pointer setup: 8 bytes (lea with disp32)
//   * vzeroupper: 3 bytes
//
// That is 138 bytes, leaving about 120 for the rest: the stack probe, the varargs shadow-slot
// spills, or the OSR saves. Counting those, the worst case is about 181 bytes (OSR), or 199 once
// R30 and R31, nonvolatile in the Windows ABI, are saved. So UNW_FLAG_LARGE is not implemented;
// the noway_asserts in unwindAllocWodV3 guard the WOD count and the prolog IP offsets, as V1 does
// for its 8-bit code offsets. If one ever fires, UNW_FLAG_LARGE can be added then.
//
// By the same calculation the worst-case epilog is about 140 bytes, so EPILOG_INFO_LARGE should
// not be needed either.
//

//------------------------------------------------------------------------
// unwindV3Enabled: Whether to record Unwind Information V3 alongside V1.
//
// Return Value:
//    True if JitUnwindV3 is set, in a DEBUG (Checked) JIT targeting Windows. Always false in a
//    release JIT, where the knob does not exist.
//
// Notes:
//    The V3 information is recorded but not yet reserved or emitted, so this changes neither the
//    generated code nor its V1 unwind information.
//
//    TODO-Unwind-V3: Linux. Except for NativeAOT, which uses CFI, the JIT emits the same
//    Windows-format unwind information on Linux, where the runtime's own unwinder reads it rather
//    than the OS. The Linux JIT will eventually need to emit Unwind V3 too, for the same reason as
//    on Windows (PUSH2/POP2 and R16-R31), once that unwinder understands it.
//
bool Compiler::unwindV3Enabled()
{
#ifdef DEBUG
    return TargetOS::IsWindows && (JitConfig.JitUnwindV3() != 0);
#else
    return false;
#endif
}

//------------------------------------------------------------------------
// unwindGetLastInsOffsetV3: Get the prolog IP offset of the instruction just emitted, the
// instruction that performs the operation being encoded.
//
// Arguments:
//    func - the function or funclet whose prolog is being generated
//
// Return Value:
//    The offset of the start of the last instruction from the start of the prolog.
//
UNATIVE_OFFSET Compiler::unwindGetLastInsOffsetV3(FuncInfoDsc* func)
{
    assert(GetEmitter()->emitGeneratingPrologOrFuncletProlog());

    if (unwindGetCurrentOffset(func) == 0)
    {
        // No instruction of this prolog has been emitted yet. Only an OSR prolog records
        // operations here, those of the Tier0 frame, which no instruction of this prolog
        // performs; see the OSR TODO under "Unwind Information V3 epilog encoding".
        assert(opts.IsOSR());
        return 0;
    }

    emitLocation* loc = func->startLoc;
    insGroup*     ig  = (loc != nullptr) ? loc->GetIG() : nullptr;
    return GetEmitter()->emitGetLastInsCodeOffsetFrom(ig);
}

void Compiler::unwindBegPrologV3()
{
    assert(GetEmitter()->emitGeneratingPrologOrFuncletProlog());

    FuncInfoDsc* func = funCurrentFunc();

    // The code locations are set up by unwindBegPrologWindows, which runs for every prolog.

    if (func->unwindV3 == nullptr)
    {
        func->unwindV3 = new (this, CMK_UnwindInfo) UnwindInfoV3;
    }

    UnwindInfoV3* uwi           = func->unwindV3;
    uwi->wodSlot                = sizeof(uwi->wods);
    uwi->ipOffsetSlot           = sizeof(uwi->ipOffsets);
    uwi->header.Version         = 3;
    uwi->header.Flags           = 0;
    uwi->header.SizeOfProlog    = 0;
    uwi->header.PayloadWords    = 0;
    uwi->header.NumberOfOps     = 0;
    uwi->header.NumberOfEpilogs = 0;
    uwi->epilogs                = nullptr;
    uwi->lastEpilog             = nullptr;
    uwi->numEpilogs             = 0;
}

//------------------------------------------------------------------------
// unwindAllocWodV3: Allocate the next prolog WOD, and record its IP offset. In an epilog, this
// allocates the next epilog WOD instead (see unwindAllocEpilogWodV3), so the encoders below serve
// both.
//
// Arguments:
//    func - the function or funclet whose prolog or epilog is being encoded
//    size - the encoded size of the WOD, in bytes
//
// Return Value:
//    Where to write the WOD.
//
BYTE* Compiler::unwindAllocWodV3(FuncInfoDsc* func, unsigned size)
{
    if (GetEmitter()->emitGeneratingEpilogOrFuncletEpilog())
    {
        return unwindAllocEpilogWodV3(func, size);
    }

    assert(GetEmitter()->emitGeneratingPrologOrFuncletProlog());
    assert(func->unwindV3 != nullptr); // Can't call this before unwindBegPrologV3

    UnwindInfoV3* uwi = func->unwindV3;

    // Can't call this after unwindReserve.
    // TODO-Unwind-V3: Nothing sets NumberOfOps yet, so this holds trivially until the V3
    // reserve path fills it in, as unwindReserveFuncHelper does CountOfUnwindCodes for V1.
    assert(uwi->header.NumberOfOps == 0);

    // Codegen stays well within the limits checked below; see "Limits" above.
    //
    // If this fires, the prolog has more than UNWIND_INFO_V3_MAX_OPS (31) WODs, the most that
    // NumberOfOps can hold.
    noway_assert(uwi->ipOffsetSlot > 0);

    // If this fires, the WOD pool is full. The pool holds 31 of the largest WOD, so the check above
    // fires first; this one only guards the buffer.
    noway_assert(uwi->wodSlot >= size);

    unsigned int cbProlog = unwindGetLastInsOffsetV3(func);

    // If this fires, a prolog IP offset is beyond 255 bytes, so the prolog would need
    // UNW_FLAG_LARGE (16-bit offsets and SizeOfProlog).
    noway_assert((BYTE)cbProlog == cbProlog);
    // TODO-Unwind-V3: This checks where each WOD's instruction starts. SizeOfProlog, the end of the
    // last one, must also fit in 8 bits; noway_assert that in the V3 reserve path when it sets it.
    uwi->ipOffsets[--uwi->ipOffsetSlot] = (BYTE)cbProlog;

    return &uwi->wods[uwi->wodSlot -= size];
}

void Compiler::unwindPushV3(regNumber reg)
{
    FuncInfoDsc* func = funCurrentFunc();

    if ((RBM_CALLEE_SAVED & genRegMask(reg))
#if ETW_EBP_FRAMED
        // In case of ETW_EBP_FRAMED defined the REG_FPBASE (RBP)
        // is excluded from the callee-save register list.
        // Make sure the register gets PUSH unwind info in this case,
        // since it is pushed as a frame register.
        || (reg == REG_FPBASE)
#endif // ETW_EBP_FRAMED
    )
    {
        assert(genIsValidIntReg(reg));
        WOD_PUSH* wod = (WOD_PUSH*)unwindAllocWodV3(func, sizeof(WOD_PUSH));
        wod->OpCode   = WOD_OP_PUSH;
        wod->Register = (UCHAR)reg;
        assert((regNumber)wod->Register == reg);
    }
    else
    {
        // Push of a volatile register is just a small stack allocation
        WOD_ALLOC_SMALL* wod = (WOD_ALLOC_SMALL*)unwindAllocWodV3(func, sizeof(WOD_ALLOC_SMALL));
        wod->OpCode          = WOD_OP_ALLOC_SMALL;
        wod->Size            = 0;
    }
}

void Compiler::unwindPush2V3(regNumber reg1, regNumber reg2)
{
    FuncInfoDsc* func = funCurrentFunc();

    assert(genIsValidIntReg(reg1) && genIsValidIntReg(reg2));

    if (((RBM_CALLEE_SAVED & genRegMask(reg1)) == RBM_NONE) || ((RBM_CALLEE_SAVED & genRegMask(reg2)) == RBM_NONE))
    {
        // A volatile register is not saved, so describe the PUSH2 as its two pushes, in push
        // order. unwindPushV3 turns the push of a volatile register into a small stack allocation.
        // Both WODs get this instruction's IP offset.
        unwindPushV3(reg1);
        unwindPushV3(reg2);
        return;
    }

    // TODO-Unwind-V3 (#136724): This is unreachable for now. genPushCalleeSavedRegistersFromMaskAPX
    // pushes registers in descending order, so reg1 > reg2 for every PUSH2 it emits. Pushing in
    // ascending order (and popping to match in genPopCalleeSavedRegistersFromMaskAPX) would let
    // consecutive pairs use the one-byte WOD_PUSH_CONSECUTIVE_2; add a test for this encoding then.
    if (reg2 == REG_NEXT(reg1))
    {
        // PUSH2 of consecutive registers has a one-byte encoding.
        WOD_PUSH_CONSECUTIVE_2* wod = (WOD_PUSH_CONSECUTIVE_2*)unwindAllocWodV3(func, sizeof(WOD_PUSH_CONSECUTIVE_2));
        wod->OpCode                 = WOD_OP_PUSH_CONSECUTIVE_2;
        wod->Register               = (UCHAR)reg1;
        assert((regNumber)wod->Register == reg1);
        return;
    }

    // PUSH2 pushes reg1 first, so it ends up at [rsp + 8] and reg2 at [rsp]. WOD_PUSH2's
    // Register1 and Register2 follow the same convention.
    WOD_PUSH2* wod = (WOD_PUSH2*)unwindAllocWodV3(func, sizeof(WOD_PUSH2));
    wod->OpCode    = WOD_OP_PUSH2;
    wod->Register1 = (USHORT)reg1;
    wod->Register2 = (USHORT)reg2;
    assert((regNumber)wod->Register1 == reg1);
    assert((regNumber)wod->Register2 == reg2);
    assert(((BYTE*)wod)[0] == (BYTE)(WOD_OP_PUSH2 | ((reg1 & 0x3) << 6)));
    assert(((BYTE*)wod)[1] == (BYTE)((reg1 >> 2) | (reg2 << 3)));
}

void Compiler::unwindAllocStackV3(unsigned size)
{
    FuncInfoDsc* func = funCurrentFunc();

    assert(size % 8 == 0); // Stack size is *always* 8 byte aligned
    if (size <= 128)       // largest WOD_ALLOC_SMALL, 16 * 8
    {
        WOD_ALLOC_SMALL* wod = (WOD_ALLOC_SMALL*)unwindAllocWodV3(func, sizeof(WOD_ALLOC_SMALL));
        wod->OpCode          = WOD_OP_ALLOC_SMALL;
        wod->Size            = (size - 8) / 8;
    }
    else if (size <= 0x7FFF8) // largest WOD_ALLOC_LARGE, 0xFFFF * 8
    {
        WOD_ALLOC_LARGE* wod = (WOD_ALLOC_LARGE*)unwindAllocWodV3(func, sizeof(WOD_ALLOC_LARGE));
        wod->OpCode          = WOD_OP_ALLOC_LARGE;
        wod->Size            = (USHORT)(size / 8);
    }
    else
    {
        WOD_ALLOC_HUGE* wod = (WOD_ALLOC_HUGE*)unwindAllocWodV3(func, sizeof(WOD_ALLOC_HUGE));
        wod->OpCode         = WOD_OP_ALLOC_HUGE;
        wod->Size           = size;
    }
}

void Compiler::unwindSetFrameRegV3(regNumber reg, unsigned offset)
{
    FuncInfoDsc* func = funCurrentFunc();

    // V3 has no FrameRegister or FrameOffset in its header; both are carried by WOD_SET_FPREG,
    // in 4 bits each. There is no V3 counterpart to the Unix-only UWOP_SET_FPREG_LARGE.
    assert(genIsValidIntReg(reg) && (reg <= REG_R15)); // WOD_SET_FPREG.Register is 4 bits
    assert(offset <= UNWIND_INFO_V3_MAX_SET_FPREG);
    assert(offset % 16 == 0);

    WOD_SET_FPREG* wod = (WOD_SET_FPREG*)unwindAllocWodV3(func, sizeof(WOD_SET_FPREG));
    wod->OpCode        = WOD_OP_SET_FPREG;
    wod->Register      = (UCHAR)reg;
    wod->Offset        = (UCHAR)(offset / 16);
    assert((regNumber)wod->Register == reg);
    assert((unsigned)wod->Offset * 16 == offset);
}

void Compiler::unwindSaveRegV3(regNumber reg, unsigned offset)
{
    FuncInfoDsc* func = funCurrentFunc();

    if (RBM_CALLEE_SAVED & genRegMask(reg))
    {
        if (genIsValidFloatReg(reg))
        {
            unsigned unwindRegNum = reg - XMMBASE;
            assert(unwindRegNum <= 15); // WOD_SAVE_XMM128.Register is 4 bits

            // As per AMD64 ABI, if saving entire xmm reg, then offset need to be scaled by 16.
            if (offset < 0x80000) // same limit as V1; WOD_SAVE_XMM128 reaches 0xFFFF * 16
            {
                assert(offset % 16 == 0);
                WOD_SAVE_XMM128* wod = (WOD_SAVE_XMM128*)unwindAllocWodV3(func, sizeof(WOD_SAVE_XMM128));
                wod->OpCode          = WOD_OP_SAVE_XMM128;
                wod->Register        = (UCHAR)unwindRegNum;
                wod->Displacement    = (USHORT)(offset / 16);
                assert((unsigned)wod->Register == unwindRegNum);
            }
            else
            {
                WOD_SAVE_XMM128_FAR* wod = (WOD_SAVE_XMM128_FAR*)unwindAllocWodV3(func, sizeof(WOD_SAVE_XMM128_FAR));
                wod->OpCode              = WOD_OP_SAVE_XMM128_FAR;
                wod->Register            = (UCHAR)unwindRegNum;
                wod->Displacement        = offset;
                assert((unsigned)wod->Register == unwindRegNum);
            }
        }
        else
        {
            assert(genIsValidIntReg(reg));

            if (offset < 0x80000) // largest WOD_SAVE_NONVOL, 0xFFFF * 8
            {
                assert(offset % 8 == 0);
                WOD_SAVE_NONVOL* wod = (WOD_SAVE_NONVOL*)unwindAllocWodV3(func, sizeof(WOD_SAVE_NONVOL));
                wod->OpCode          = WOD_OP_SAVE_NONVOL;
                wod->Register        = (UCHAR)reg;
                wod->Displacement    = (USHORT)(offset / 8);
                assert((regNumber)wod->Register == reg);
            }
            else
            {
                WOD_SAVE_NONVOL_FAR* wod = (WOD_SAVE_NONVOL_FAR*)unwindAllocWodV3(func, sizeof(WOD_SAVE_NONVOL_FAR));
                wod->OpCode              = WOD_OP_SAVE_NONVOL_FAR;
                wod->Register            = (UCHAR)reg;
                wod->Displacement        = offset;
                assert((regNumber)wod->Register == reg);
            }
        }
    }
}

//------------------------------------------------------------------------
// Unwind Information V3 epilog encoding.
//
// V1 does not describe AMD64 epilogs at all: its unwinder recognizes an epilog by disassembling
// it, which it cannot do for POP2. V3 describes each epilog with its own WODs, IP offsets and
// final instruction, so these have no V1 counterpart.
//
// An epilog operation is described by the WOD of the prolog operation it undoes: a pop by
// WOD_PUSH, a stack deallocation by the matching allocation, and so on. So these reuse the prolog
// encoders above, which unwindAllocWodV3 points at the current epilog. As in the prolog, each is
// called after the instruction it describes is emitted, and records where that instruction
// starts. The WODs are in forward execution order, the first being the epilog instruction
// closest to the function body.
//
// An epilog is generated after the prolog of its function or funclet: the main function's in
// genFnProlog, a funclet's ahead of its epilogs in the placeholder list. So unwindBegPrologV3
// has always run first.
//
// TODO-Unwind-V3: Without XMM callee-saves, an epilog's WODs repeat the prolog's in the same order
// (both start at the operation closest to the body), and identical epilogs repeat each other. So
// when the unwind information is emitted, an epilog's EPILOG_INFO_EX_V3.FirstOp can point at the
// prolog's or an earlier epilog's WODs, or the descriptor can set NumberOfOps to 0 and inherit
// those of the previous one. Without this deduplication every epilog appends its own WODs, which
// counts against UNWIND_INFO_V3_MAX_PAYLOAD_BYTES. Each epilog keeps its own WODs here because
// not every epilog mirrors its prolog: see the OSR TODO below, and unwindSetSPFromFrameRegV3.
//
// TODO-Unwind-V3: An OSR epilog does not mirror the OSR prolog. Its single "add rsp" undoes the
// OSR frame allocation, the fake call slot, the frame chain link and part of the Tier0 frame, which
// the prolog describes with separate allocations; and it pops the callee-saves the OSR prolog saved
// with movs (WOD_SAVE_NONVOL), along with those the Tier0 prolog pushed. The OSR prolog also
// records the Tier0 operations at IP offset 0, which in V3 is the offset of the instruction that
// performs an operation rather than the end of it. Codegen calls the V3 encoders in OSR prologs and
// epilogs as for any other, but the resulting description has not been worked out or verified.
//
// TODO-Unwind-V3: With hot/cold splitting the cold section has its own unwind information, so
// the epilogs recorded here must be divided between the hot and cold sections, by the section
// their startLoc falls in, when the unwind information is emitted.
//

//------------------------------------------------------------------------
// unwindBegEpilogV3: Start recording an epilog. Called before any of its instructions is
// emitted, so the current location is the start of the epilog.
//
void Compiler::unwindBegEpilogV3()
{
    assert(GetEmitter()->emitGeneratingEpilogOrFuncletEpilog());

    FuncInfoDsc* func = funCurrentFunc();
    assert(func->unwindV3 != nullptr); // Can't call this before unwindBegPrologV3

    UnwindInfoV3* uwi = func->unwindV3;

    // The previous epilog must have been ended.
    assert((uwi->lastEpilog == nullptr) || (uwi->lastEpilog->lastInsLoc != nullptr));

    // Can't call this after unwindReserve. The epilogs are counted in numEpilogs; as with
    // NumberOfOps (see unwindAllocWodV3), the header field is only filled in from it when the
    // unwind information is reserved.
    // TODO-Unwind-V3: The V3 reserve path, which will set NumberOfEpilogs, does not exist yet.
    assert(uwi->header.NumberOfEpilogs == 0);

    // If this fires, the function or funclet has more than UNWIND_INFO_V3_MAX_EPILOGS (7) epilogs,
    // the most that NumberOfEpilogs can hold. Returns are merged, but every fast tail call has an
    // epilog of its own, so this can be reached, and with JitUnwindV3 enabled it is: for example by
    // System.MemoryExtensions.Equals(ReadOnlySpan<char>, ReadOnlySpan<char>, StringComparison).
    // TODO-Unwind-V3: Describe the excess epilogs in sub-fragments with chained unwind information.
    noway_assert(uwi->numEpilogs < UNWIND_INFO_V3_MAX_EPILOGS);
    uwi->numEpilogs++;

    UnwindEpilogV3* epi = new (this, CMK_UnwindInfo) UnwindEpilogV3;
    epi->next           = nullptr;
    epi->startLoc       = new (this, CMK_UnwindInfo) emitLocation(GetEmitter());
    epi->lastInsLoc     = nullptr;
    epi->wodSize        = 0;
    epi->numOps         = 0;

    if (uwi->lastEpilog == nullptr)
    {
        uwi->epilogs = epi;
    }
    else
    {
        uwi->lastEpilog->next = epi;
    }

    uwi->lastEpilog = epi;
}

//------------------------------------------------------------------------
// unwindAllocEpilogWodV3: Allocate the next WOD of the current epilog, and record the location
// of its instruction.
//
// Arguments:
//    func - the function or funclet whose epilog is being encoded
//    size - the encoded size of the WOD, in bytes
//
// Return Value:
//    Where to write the WOD.
//
BYTE* Compiler::unwindAllocEpilogWodV3(FuncInfoDsc* func, unsigned size)
{
    assert(GetEmitter()->emitGeneratingEpilogOrFuncletEpilog());
    assert(func->unwindV3 != nullptr); // Can't call this before unwindBegPrologV3

    UnwindEpilogV3* epi = func->unwindV3->lastEpilog;

    // Can't call this before unwindBegEpilogV3, or after unwindEndEpilogV3.
    assert((epi != nullptr) && (epi->lastInsLoc == nullptr));

    // The epilog undoes the prolog's operations, so it stays within the same limits; see "Limits"
    // above.
    //
    // If this fires, the epilog has more than UNWIND_INFO_V3_MAX_OPS (31) WODs, the most that
    // EPILOG_INFO_V3.NumberOfOps can hold.
    noway_assert(epi->numOps < UNWIND_INFO_V3_MAX_OPS);

    // If this fires, the WOD buffer is full. It holds 31 of the largest WOD, so the check above
    // fires first; this one only guards the buffer.
    noway_assert(epi->wodSize + size <= sizeof(epi->wods));

    // TODO-Unwind-V3: Epilog IP offsets are only known once the code is emitted. Without
    // EPILOG_INFO_LARGE they must fit in 8 bits; noway_assert that where they are computed.
    epi->ipOffsetLocs[epi->numOps++] = unwindGetLastInsLocationV3(epi);

    BYTE* wod = &epi->wods[epi->wodSize];
    epi->wodSize += size;
    return wod;
}

void Compiler::unwindPopV3(regNumber reg)
{
    // A pop is described by the same WOD as the push it undoes, and the pop of a volatile register
    // by a small stack allocation.
    unwindPushV3(reg);
}

void Compiler::unwindPop2V3(regNumber reg1, regNumber reg2)
{
    assert(genIsValidIntReg(reg1) && genIsValidIntReg(reg2));

    if (((RBM_CALLEE_SAVED & genRegMask(reg1)) == RBM_NONE) || ((RBM_CALLEE_SAVED & genRegMask(reg2)) == RBM_NONE))
    {
        // As in unwindPush2V3, describe the POP2 as its two pops, in pop order. Both WODs get
        // this instruction's IP offset.
        unwindPopV3(reg1);
        unwindPopV3(reg2);
        return;
    }

    // POP2 pops reg1 first, from [rsp], and then reg2, from [rsp + 8]. So "pop2 reg1, reg2" undoes
    // "push2 reg2, reg1", and is described by that instruction's WOD.
    unwindPush2V3(reg2, reg1);
}

void Compiler::unwindDeallocStackV3(unsigned size)
{
    // Described by the same WOD as the allocation it undoes.
    unwindAllocStackV3(size);
}

//------------------------------------------------------------------------
// unwindSetSPFromFrameRegV3: Encode the epilog instruction that restores the stack pointer from
// the frame register, "lea rsp, [reg - disp]".
//
// The prolog allocates the local frame before it establishes the frame register, and this one
// instruction undoes both: it leaves the stack pointer at the pushed callee-saves, where the
// prolog's allocation started, not where the frame register was established. So it is described
// by two WODs, both with its IP offset: the WOD_SET_FPREG it undoes, and then the allocation.
// Unwinding WOD_SET_FPREG alone recovers the stack pointer only as it was after the allocation, so
// an unwind from this instruction would then pop the callee-saves from inside the local frame.
//
// The prolog saves the XMM callee-saves between the allocation and the frame register, but the
// epilog restores them before this instruction. So with XMM callee-saves, the WODs of such an
// epilog are not in the same order as the prolog's.
//
// Arguments:
//    reg       - the frame register
//    offset    - the offset of the frame register from the stack pointer, as the prolog passed it
//                to unwindSetFrameRegV3. This is the WOD_SET_FPREG offset, not the lea displacement.
//    frameSize - the size of the local frame the prolog allocated before establishing the frame
//                register, as it passed it to unwindAllocStackV3; 0 if it allocated none.
//
void Compiler::unwindSetSPFromFrameRegV3(regNumber reg, unsigned offset, unsigned frameSize)
{
    // Described by the same WODs as the frame register establishment and the allocation it undoes,
    // in the order the prolog unwinds them.
    unwindSetFrameRegV3(reg, offset);

    if (frameSize != 0)
    {
        unwindDeallocStackV3(frameSize);
    }
}

//------------------------------------------------------------------------
// unwindRestoreRegV3: Encode an epilog instruction that reloads a register the prolog saved to
// the stack. On Windows that is XMM6-XMM15; integer callee-saves are pushed and popped.
//
// Arguments:
//    reg    - the register being reloaded
//    offset - the offset of its slot, as the prolog passed it to unwindSaveRegV3
//
void Compiler::unwindRestoreRegV3(regNumber reg, unsigned offset)
{
    // Described by the same WOD as the save it undoes.
    unwindSaveRegV3(reg, offset);
}

//------------------------------------------------------------------------
// unwindEndEpilogV3: Record the instruction that ends the current epilog, and so its
// IpOffsetOfLastInstruction. Called at the end of epilog generation, after that instruction,
// the ret or the jmp of a tail call, is emitted. That is not the start of the exit sequence the
// emitter marks with emitStartExitSeq: a jmp through a register follows the mov that loads it.
//
void Compiler::unwindEndEpilogV3()
{
    assert(GetEmitter()->emitGeneratingEpilogOrFuncletEpilog());

    FuncInfoDsc* func = funCurrentFunc();
    assert(func->unwindV3 != nullptr); // Can't call this before unwindBegPrologV3

    UnwindEpilogV3* epi = func->unwindV3->lastEpilog;

    // Can't call this before unwindBegEpilogV3, or twice for one epilog.
    assert((epi != nullptr) && (epi->lastInsLoc == nullptr));

    // TODO-Unwind-V3: Like the IP offsets, IpOffsetOfLastInstruction must fit in 8 bits without
    // EPILOG_INFO_LARGE; noway_assert that where it is computed.
    epi->lastInsLoc = unwindGetLastInsLocationV3(epi);
}

//------------------------------------------------------------------------
// unwindGetLastInsLocationV3: Get the location of the instruction just emitted in an epilog.
//
// Arguments:
//    epi - the epilog being generated
//
// Return Value:
//    The location of the start of the last instruction emitted.
//
emitLocation* Compiler::unwindGetLastInsLocationV3(UnwindEpilogV3* epi)
{
    // An instruction of this epilog must have been emitted. Before that, the emitter's last
    // instruction is in code generated earlier.
    assert(!epi->startLoc->IsCurrentLocation(GetEmitter()));

    emitLocation* loc = new (this, CMK_UnwindInfo) emitLocation();
    GetEmitter()->emitGetLastInsLocation(loc);
    return loc;
}

//------------------------------------------------------------------------
// unwindGetEpilogOffsetV3: Get the offset of an epilog instruction from the start of its epilog,
// as V3 encodes the epilog IP offsets and IpOffsetOfLastInstruction.
//
// Arguments:
//    epi - the epilog
//    loc - the location of one of its instructions: an entry of ipOffsetLocs, or lastInsLoc
//
// Return Value:
//    The offset of the instruction from the start of the epilog.
//
// Notes:
//    Only valid once the code has been emitted, when the emitter locations are final. Without
//    EPILOG_INFO_LARGE the result must fit in 8 bits; the code that encodes it checks that (see
//    the TODOs in unwindAllocEpilogWodV3 and unwindEndEpilogV3).
//
UNATIVE_OFFSET Compiler::unwindGetEpilogOffsetV3(UnwindEpilogV3* epi, emitLocation* loc)
{
    assert((epi != nullptr) && (loc != nullptr));

    UNATIVE_OFFSET epilogStart = epi->startLoc->CodeOffset(GetEmitter());
    UNATIVE_OFFSET insOffset   = loc->CodeOffset(GetEmitter());
    assert(insOffset >= epilogStart);

    return insOffset - epilogStart;
}

#ifdef UNIX_AMD64_ABI
void Compiler::unwindSaveRegCFI(regNumber reg, unsigned offset)
{
    assert(GetEmitter()->emitGeneratingPrologOrFuncletProlog());

    if (RBM_CALLEE_SAVED & genRegMask(reg))
    {
        FuncInfoDsc* func = funCurrentFunc();

        unsigned int cbProlog = unwindGetCurrentOffset(func);
        createCfiCode(func, cbProlog, CFI_REL_OFFSET, mapRegNumToDwarfReg(reg), offset);
    }
}
#endif // UNIX_AMD64_ABI

#ifdef DEBUG

//------------------------------------------------------------------------
// DumpUnwindInfo: Dump the unwind data.
//
// Arguments:
//    isHotCode   - true if this unwind data is for the hot section, false otherwise.
//    startOffset - byte offset of the code start that this unwind data represents.
//    endOffset   - byte offset of the code end   that this unwind data represents.
//    pHeader     - pointer to the unwind data blob.
//
void DumpUnwindInfo(bool                     isHotCode,
                    UNATIVE_OFFSET           startOffset,
                    UNATIVE_OFFSET           endOffset,
                    const UNWIND_INFO* const pHeader)
{
    printf("Unwind Info%s:\n", isHotCode ? "" : " COLD");
    printf("  >> Start offset   : 0x%06x (not in unwind data)\n", dspOffset(startOffset));
    printf("  >>   End offset   : 0x%06x (not in unwind data)\n", dspOffset(endOffset));

    if (pHeader == nullptr)
    {
        // Cold AMD64 code doesn't have unwind info; the VM creates chained unwind info.
        assert(!isHotCode);
        return;
    }

    printf("  Version           : %u\n", pHeader->Version);
    printf("  Flags             : 0x%02x", pHeader->Flags);
    if (pHeader->Flags)
    {
        const UCHAR flags = pHeader->Flags;
        printf(" (");
        if (flags & UNW_FLAG_EHANDLER)
        {
            printf(" UNW_FLAG_EHANDLER");
        }
        if (flags & UNW_FLAG_UHANDLER)
        {
            printf(" UNW_FLAG_UHANDLER");
        }
        if (flags & UNW_FLAG_CHAININFO)
        {
            printf(" UNW_FLAG_CHAININFO");
        }
        printf(")");
    }
    printf("\n");
    printf("  SizeOfProlog      : 0x%02X\n", pHeader->SizeOfProlog);
    printf("  CountOfUnwindCodes: %u\n", pHeader->CountOfUnwindCodes);
    printf("  FrameRegister     : %s (%u)\n",
           (pHeader->FrameRegister == 0) ? "none" : getRegName(pHeader->FrameRegister),
           pHeader->FrameRegister); // RAX (0) is not allowed as a frame register
    if (pHeader->FrameRegister == 0)
    {
        printf("  FrameOffset       : N/A (no FrameRegister) (Value=%u)\n", pHeader->FrameOffset);
    }
    else
    {
        printf("  FrameOffset       : %u * 16 = 0x%02X\n", pHeader->FrameOffset, pHeader->FrameOffset * 16);
    }
    printf("  UnwindCodes       :\n");

    for (unsigned i = 0; i < pHeader->CountOfUnwindCodes; i++)
    {
        const UNWIND_CODE* const pCode = &(pHeader->UnwindCode[i]);
        switch (pCode->UnwindOp)
        {
            case UWOP_PUSH_NONVOL:
                printf("    CodeOffset: 0x%02X UnwindOp: UWOP_PUSH_NONVOL (%u)     OpInfo: %s (%u)\n",
                       pCode->CodeOffset, pCode->UnwindOp, getRegName(pCode->OpInfo), pCode->OpInfo);
                break;

            case UWOP_ALLOC_LARGE:
                printf("    CodeOffset: 0x%02X UnwindOp: UWOP_ALLOC_LARGE (%u)     OpInfo: %u - ", pCode->CodeOffset,
                       pCode->UnwindOp, pCode->OpInfo);
                if (pCode->OpInfo == 0)
                {
                    i++;
                    printf("Scaled small  \n      Size: %u * 8 = %u = 0x%05X\n", pHeader->UnwindCode[i].FrameOffset,
                           pHeader->UnwindCode[i].FrameOffset * 8, pHeader->UnwindCode[i].FrameOffset * 8);
                }
                else if (pCode->OpInfo == 1)
                {
                    i++;
                    printf("Unscaled large\n      Size: %u = 0x%08X\n\n", *(ULONG*)&(pHeader->UnwindCode[i]),
                           *(ULONG*)&(pHeader->UnwindCode[i]));
                    i++;
                }
                else
                {
                    printf("Unknown\n");
                }
                break;

            case UWOP_ALLOC_SMALL:
                printf("    CodeOffset: 0x%02X UnwindOp: UWOP_ALLOC_SMALL (%u)     OpInfo: %u * 8 + 8 = %u = 0x%02X\n",
                       pCode->CodeOffset, pCode->UnwindOp, pCode->OpInfo, pCode->OpInfo * 8 + 8, pCode->OpInfo * 8 + 8);
                break;

            case UWOP_SET_FPREG:
                printf("    CodeOffset: 0x%02X UnwindOp: UWOP_SET_FPREG (%u)       OpInfo: Unused (%u)\n",
                       pCode->CodeOffset, pCode->UnwindOp, pCode->OpInfo); // This should be zero
                break;

#ifdef UNIX_AMD64_ABI

            case UWOP_SET_FPREG_LARGE:
            {
                printf("    CodeOffset: 0x%02X UnwindOp: UWOP_SET_FPREG_LARGE (%u) OpInfo: Unused (%u)\n",
                       pCode->CodeOffset, pCode->UnwindOp, pCode->OpInfo); // This should be zero
                i++;
                unsigned offset = *(ULONG*)&(pHeader->UnwindCode[i]);
                i++;
                printf("      Scaled Offset: %u * 16 = %u = 0x%08X\n", offset, offset * 16, offset * 16);
                if ((offset & 0xF0000000) != 0)
                {
                    printf("      Illegal unscaled offset: too large\n");
                }
            }
            break;

#endif // UNIX_AMD64_ABI

            case UWOP_SAVE_NONVOL:
                printf("    CodeOffset: 0x%02X UnwindOp: UWOP_SAVE_NONVOL (%u)     OpInfo: %s (%u)\n",
                       pCode->CodeOffset, pCode->UnwindOp, getRegName(pCode->OpInfo), pCode->OpInfo);
                i++;
                printf("      Scaled Small Offset: %u * 8 = %u = 0x%05X\n", pHeader->UnwindCode[i].FrameOffset,
                       pHeader->UnwindCode[i].FrameOffset * 8, pHeader->UnwindCode[i].FrameOffset * 8);
                break;

            case UWOP_SAVE_NONVOL_FAR:
                printf("    CodeOffset: 0x%02X UnwindOp: UWOP_SAVE_NONVOL_FAR (%u) OpInfo: %s (%u)\n",
                       pCode->CodeOffset, pCode->UnwindOp, getRegName(pCode->OpInfo), pCode->OpInfo);
                i++;
                printf("      Unscaled Large Offset: 0x%08X\n\n", *(ULONG*)&(pHeader->UnwindCode[i]));
                i++;
                break;

            case UWOP_SAVE_XMM128:
                printf("    CodeOffset: 0x%02X UnwindOp: UWOP_SAVE_XMM128 (%u)     OpInfo: XMM%u (%u)\n",
                       pCode->CodeOffset, pCode->UnwindOp, pCode->OpInfo, pCode->OpInfo);
                i++;
                printf("      Scaled Small Offset: %u * 16 = %u = 0x%05X\n", pHeader->UnwindCode[i].FrameOffset,
                       pHeader->UnwindCode[i].FrameOffset * 16, pHeader->UnwindCode[i].FrameOffset * 16);
                break;

            case UWOP_SAVE_XMM128_FAR:
                printf("    CodeOffset: 0x%02X UnwindOp: UWOP_SAVE_XMM128_FAR (%u) OpInfo: XMM%u (%u)\n",
                       pCode->CodeOffset, pCode->UnwindOp, pCode->OpInfo, pCode->OpInfo);
                i++;
                printf("      Unscaled Large Offset: 0x%08X\n\n", *(ULONG*)&(pHeader->UnwindCode[i]));
                i++;
                break;

            case UWOP_EPILOG:
            case UWOP_SPARE_CODE:
            case UWOP_PUSH_MACHFRAME:
            default:
                printf("    Unrecognized UNWIND_CODE: 0x%04X\n", *(USHORT*)pCode);
                break;
        }
    }
}

//------------------------------------------------------------------------
// DumpWodV3: Dump one Unwind Information V3 winding operation descriptor (WOD), on one line:
// its bytes, its name and opcode, and its decoded operands.
//
// Arguments:
//    pWod - the WOD, which need not be aligned.
//
// Return Value:
//    The size of the WOD in bytes, or 0 if its opcode is not recognized. WODs are variable
//    length, so a caller dumping a sequence of them cannot continue past an unrecognized one.
//
// Notes:
//    The opcode is decoded in the order of the specification's opcode dispatch table: the 3-bit
//    opcodes, then the 4-bit ones, the 6-bit one and finally the 8-bit ones.
//
static unsigned DumpWodV3(const BYTE* pWod)
{
    const BYTE b0 = pWod[0];
    unsigned   opCode;

    if ((b0 & 0x07) >= WOD_OP_PUSH)
    {
        opCode = b0 & 0x07;
    }
    else if (((b0 & 0x0F) >= WOD_OP_ALLOC_SMALL) && ((b0 & 0x0F) <= WOD_OP_SAVE_XMM128))
    {
        opCode = b0 & 0x0F;
    }
    else if ((b0 & 0x3F) == WOD_OP_PUSH2)
    {
        opCode = WOD_OP_PUSH2;
    }
    else if (b0 <= WOD_OP_PUSH_CANONICAL_FRAME)
    {
        opCode = b0;
    }
    else
    {
        printf("%-15s Unrecognized WOD: 0x%02X\n", "", b0);
        return 0;
    }

    const char* name;
    unsigned    size;

    switch (opCode)
    {
        case WOD_OP_SET_FPREG:
            name = "WOD_SET_FPREG";
            size = sizeof(WOD_SET_FPREG);
            break;
        case WOD_OP_ALLOC_HUGE:
            name = "WOD_ALLOC_HUGE";
            size = sizeof(WOD_ALLOC_HUGE);
            break;
        case WOD_OP_ALLOC_LARGE:
            name = "WOD_ALLOC_LARGE";
            size = sizeof(WOD_ALLOC_LARGE);
            break;
        case WOD_OP_PUSH_CANONICAL_FRAME:
            name = "WOD_PUSH_CANONICAL_FRAME";
            size = sizeof(WOD_PUSH_CANONICAL_FRAME);
            break;
        case WOD_OP_PUSH:
            name = "WOD_PUSH";
            size = sizeof(WOD_PUSH);
            break;
        case WOD_OP_SAVE_NONVOL_FAR:
            name = "WOD_SAVE_NONVOL_FAR";
            size = sizeof(WOD_SAVE_NONVOL_FAR);
            break;
        case WOD_OP_SAVE_NONVOL:
            name = "WOD_SAVE_NONVOL";
            size = sizeof(WOD_SAVE_NONVOL);
            break;
        case WOD_OP_PUSH_CONSECUTIVE_2:
            name = "WOD_PUSH_CONSECUTIVE_2";
            size = sizeof(WOD_PUSH_CONSECUTIVE_2);
            break;
        case WOD_OP_ALLOC_SMALL:
            name = "WOD_ALLOC_SMALL";
            size = sizeof(WOD_ALLOC_SMALL);
            break;
        case WOD_OP_SAVE_XMM128_FAR:
            name = "WOD_SAVE_XMM128_FAR";
            size = sizeof(WOD_SAVE_XMM128_FAR);
            break;
        case WOD_OP_SAVE_XMM128:
            name = "WOD_SAVE_XMM128";
            size = sizeof(WOD_SAVE_XMM128);
            break;
        case WOD_OP_PUSH2:
            name = "WOD_PUSH2";
            size = sizeof(WOD_PUSH2);
            break;
        default:
            unreached();
    }

    // The bytes, padded to the largest WOD (5 bytes).
    for (unsigned i = 0; i < sizeof(WOD_ALLOC_HUGE); i++)
    {
        if (i < size)
        {
            printf("%02X ", pWod[i]);
        }
        else
        {
            printf("   ");
        }
    }

    printf("%-24s (%2u)  ", name, opCode);

    switch (opCode)
    {
        case WOD_OP_SET_FPREG:
        {
            const WOD_SET_FPREG* wod = (const WOD_SET_FPREG*)pWod;
            printf("Register: %s (%u)  Offset: %u * 16 = 0x%X\n", getRegName((unsigned)wod->Register),
                   wod->Register, wod->Offset, wod->Offset * 16);
            break;
        }
        case WOD_OP_ALLOC_HUGE:
        {
            const WOD_ALLOC_HUGE* wod = (const WOD_ALLOC_HUGE*)pWod;
            printf("Size: 0x%X\n", wod->Size);
            break;
        }
        case WOD_OP_ALLOC_LARGE:
        {
            const WOD_ALLOC_LARGE* wod = (const WOD_ALLOC_LARGE*)pWod;
            printf("Size: %u * 8 = 0x%X\n", wod->Size, wod->Size * 8);
            break;
        }
        case WOD_OP_PUSH_CANONICAL_FRAME:
        {
            const WOD_PUSH_CANONICAL_FRAME* wod = (const WOD_PUSH_CANONICAL_FRAME*)pWod;
            printf("Type: %u\n", wod->Type);
            break;
        }
        case WOD_OP_PUSH:
        {
            const WOD_PUSH* wod = (const WOD_PUSH*)pWod;
            printf("Register: %s (%u)\n", getRegName((unsigned)wod->Register), wod->Register);
            break;
        }
        case WOD_OP_SAVE_NONVOL_FAR:
        {
            const WOD_SAVE_NONVOL_FAR* wod = (const WOD_SAVE_NONVOL_FAR*)pWod;
            printf("Register: %s (%u)  Displacement: 0x%X\n", getRegName((unsigned)wod->Register), wod->Register,
                   wod->Displacement);
            break;
        }
        case WOD_OP_SAVE_NONVOL:
        {
            const WOD_SAVE_NONVOL* wod = (const WOD_SAVE_NONVOL*)pWod;
            printf("Register: %s (%u)  Displacement: %u * 8 = 0x%X\n", getRegName((unsigned)wod->Register),
                   wod->Register, wod->Displacement, wod->Displacement * 8);
            break;
        }
        case WOD_OP_PUSH_CONSECUTIVE_2:
        {
            // Pushes Register and then Register + 1, so Register 31 is invalid.
            const WOD_PUSH_CONSECUTIVE_2* wod = (const WOD_PUSH_CONSECUTIVE_2*)pWod;
            if (wod->Register < 31)
            {
                printf("Registers: %s (%u), %s (%u)\n", getRegName((unsigned)wod->Register), wod->Register,
                       getRegName((unsigned)wod->Register + 1), wod->Register + 1);
            }
            else
            {
                printf("Registers: invalid (%u)\n", wod->Register);
            }
            break;
        }
        case WOD_OP_ALLOC_SMALL:
        {
            const WOD_ALLOC_SMALL* wod = (const WOD_ALLOC_SMALL*)pWod;
            printf("Size: %u * 8 + 8 = 0x%X\n", wod->Size, wod->Size * 8 + 8);
            break;
        }
        case WOD_OP_SAVE_XMM128_FAR:
        {
            const WOD_SAVE_XMM128_FAR* wod = (const WOD_SAVE_XMM128_FAR*)pWod;
            printf("Register: xmm%u  Displacement: 0x%X\n", wod->Register, wod->Displacement);
            break;
        }
        case WOD_OP_SAVE_XMM128:
        {
            const WOD_SAVE_XMM128* wod = (const WOD_SAVE_XMM128*)pWod;
            printf("Register: xmm%u  Displacement: %u * 16 = 0x%X\n", wod->Register, wod->Displacement,
                   wod->Displacement * 16);
            break;
        }
        case WOD_OP_PUSH2:
        {
            // PUSH2 pushes Register1 first, so it ends up at [rsp + 8] and Register2 at [rsp].
            const WOD_PUSH2* wod = (const WOD_PUSH2*)pWod;
            printf("Register1: %s (%u)  Register2: %s (%u)\n", getRegName((unsigned)wod->Register1), wod->Register1,
                   getRegName((unsigned)wod->Register2), wod->Register2);
            break;
        }
        default:
            unreached();
    }

    return size;
}

//------------------------------------------------------------------------
// Compiler::unwindDumpV3: Dump the Unwind Information V3 recorded for a function or funclet.
//
// Arguments:
//    func        - the function or funclet
//    startOffset - the offset of the start of its code
//    endOffset   - the offset of the end of its code
//
// Notes:
//    Called after the V1 unwind information is dumped, under JitUnwindDump and JitUnwindV3.
//
//    TODO-Unwind-V3: The V3 information is not encoded yet, so this dumps it as recorded during
//    codegen, with the epilog IP offsets resolved from their emitter locations. Once it is
//    encoded, DumpUnwindInfo should dispatch on the version and decode the encoded information,
//    as it does for V1, and this should be replaced; DumpWodV3 and unwindGetEpilogOffsetV3 carry
//    over.
//
void Compiler::unwindDumpV3(FuncInfoDsc* func, UNATIVE_OFFSET startOffset, UNATIVE_OFFSET endOffset)
{
    UnwindInfoV3* uwi = func->unwindV3;
    assert(uwi != nullptr); // unwindBegPrologV3 runs for every prolog when JitUnwindV3 is enabled

    printf("Unwind Info V3 (recorded, not encoded):\n");
    printf("  >> Start offset   : 0x%06x (not in unwind data)\n", dspOffset(startOffset));
    printf("  >>   End offset   : 0x%06x (not in unwind data)\n", dspOffset(endOffset));

    // The prolog WODs and IP offsets fill their arrays from the end, in reverse execution order.
    const unsigned numPrologOps = sizeof(uwi->ipOffsets) - uwi->ipOffsetSlot;
    const BYTE*    pWod         = &uwi->wods[uwi->wodSlot];

    printf("  Prolog WODs (%u, reverse execution order):\n", numPrologOps);
    for (unsigned i = 0; i < numPrologOps; i++)
    {
        printf("    IpOffset: 0x%02X  ", uwi->ipOffsets[uwi->ipOffsetSlot + i]);
        const unsigned size = DumpWodV3(pWod);
        if (size == 0)
        {
            assert(!"Unrecognized prolog WOD");
            return;
        }
        pWod += size;
    }
    assert(pWod == &uwi->wods[sizeof(uwi->wods)]);

    printf("  Epilogs (%u):\n", uwi->numEpilogs);

    unsigned index = 0;
    for (UnwindEpilogV3* epi = uwi->epilogs; epi != nullptr; epi = epi->next, index++)
    {
        assert(epi->lastInsLoc != nullptr); // every epilog has been ended

        const UNATIVE_OFFSET epilogStart = epi->startLoc->CodeOffset(GetEmitter());

        // An epilog of a split main function can be in the cold section, outside the code this
        // unwind information covers. (A funclet is not split: a cold funclet is dumped as its own
        // section, with all its epilogs.)
        // TODO-Unwind-V3: Such epilogs belong to the cold section's unwind information; divide
        // them out when the unwind information is encoded. Mark them for now.
        const bool isInSection = (epilogStart >= startOffset) && (epilogStart < endOffset);

        printf("    ---- Epilog %u%s\n", index, isInSection ? "" : " (outside this section)");
        if (isInSection)
        {
            printf("    Start offset              : 0x%04x (from main function begin: 0x%06x)\n",
                   dspOffset(epilogStart - startOffset), dspOffset(epilogStart));
        }
        else
        {
            printf("    Start offset              : N/A (from main function begin: 0x%06x)\n", dspOffset(epilogStart));
        }
        printf("    IpOffsetOfLastInstruction : 0x%02X\n", unwindGetEpilogOffsetV3(epi, epi->lastInsLoc));
        printf("    WODs (%u, forward execution order):\n", epi->numOps);

        const BYTE* pEpiWod = epi->wods;
        for (unsigned i = 0; i < epi->numOps; i++)
        {
            printf("      IpOffset: 0x%02X  ", unwindGetEpilogOffsetV3(epi, epi->ipOffsetLocs[i]));
            const unsigned size = DumpWodV3(pEpiWod);
            if (size == 0)
            {
                assert(!"Unrecognized epilog WOD");
                return;
            }
            pEpiWod += size;
        }
        assert(pEpiWod == &epi->wods[epi->wodSize]);
    }

    assert(index == uwi->numEpilogs);
}

#endif // DEBUG

//------------------------------------------------------------------------
// Compiler::unwindReserve: Ask the VM to reserve space for the unwind information
// for the function and all its funclets. Called once, just before asking the VM
// for memory and emitting the generated code. Calls unwindReserveFunc() to handle
// the main function and each of the funclets, in turn.
//
void Compiler::unwindReserve()
{
    assert(!GetEmitter()->emitGeneratingPrologOrFuncletProlog());
    assert(!GetEmitter()->emitGeneratingEpilogOrFuncletEpilog());

    for (FuncInfoDsc* const func : Funcs())
    {
        unwindReserveFunc(func);
    }
}

//------------------------------------------------------------------------
// Compiler::unwindReserveFunc: Reserve the unwind information from the VM for a
// given main function or funclet.
//
// Arguments:
//    func - The main function or funclet to reserve unwind info for.
//
void Compiler::unwindReserveFunc(FuncInfoDsc* func)
{
#ifdef DEBUG
    // If fake-splitting, treat all unwind info as hot.
    if (JitConfig.JitFakeProcedureSplitting())
    {
        unwindReserveFuncHelper(func, true);
        return;
    }
#endif // DEBUG

    if (func->funKind == FUNC_ROOT)
    {
        unwindReserveFuncHelper(func, true);

        // If the function's main body is split, reserve unwind info of size 0 for the cold section.
        // If only funclets are cold, the main body is hot, so don't make a second call.
        const bool isFunctionSplit = ((fgFirstColdBlock != nullptr) && (fgFirstColdBlock != fgFirstFuncletBB));
        if (isFunctionSplit)
        {
            unwindReserveFuncHelper(func, false);
        }
    }
    else
    {
        // Make only one call for funclets.
        // If function is split and has EH, the funclets will be cold.
        const bool isFuncletHot = (fgFirstColdBlock == nullptr);
        unwindReserveFuncHelper(func, isFuncletHot);
    }
}

//------------------------------------------------------------------------
// Compiler::unwindReserveFuncHelper: Reserve the unwind information from the VM for a
// given main function or funclet, for either the hot or the cold section.
//
// Arguments:
//    func      - The main function or funclet to reserve unwind info for.
//    isHotCode - 'true' to reserve the hot section, 'false' to reserve the cold section.
//
void Compiler::unwindReserveFuncHelper(FuncInfoDsc* func, bool isHotCode)
{
    const bool isFunclet       = (func->funKind != FUNC_ROOT);
    DWORD      unwindCodeBytes = 0;

    if (isHotCode || isFunclet)
    {
#ifdef UNIX_AMD64_ABI
        if (generateCFIUnwindCodes())
        {
            unwindCodeBytes = (DWORD)(func->cfiCodes->size() * sizeof(CFI_CODE));
        }
        else
#endif // UNIX_AMD64_ABI
        {
            assert(func->unwindHeader.Version == 1);            // Can't call this before unwindBegProlog
            assert(func->unwindHeader.CountOfUnwindCodes == 0); // Only call this once per prolog

            // Set the size of the prolog to be the last encoded action
            if (func->unwindCodeSlot < sizeof(func->unwindCodes))
            {
                UNWIND_CODE* code               = (UNWIND_CODE*)&func->unwindCodes[func->unwindCodeSlot];
                func->unwindHeader.SizeOfProlog = code->CodeOffset;
            }
            else
            {
                func->unwindHeader.SizeOfProlog = 0;
            }
            func->unwindHeader.CountOfUnwindCodes =
                (BYTE)((sizeof(func->unwindCodes) - func->unwindCodeSlot) / sizeof(UNWIND_CODE));

            // Prepend the unwindHeader onto the unwind codes
            assert(func->unwindCodeSlot >= offsetof(UNWIND_INFO, UnwindCode));

            func->unwindCodeSlot -= offsetof(UNWIND_INFO, UnwindCode);
            UNWIND_INFO* pHeader = (UNWIND_INFO*)&func->unwindCodes[func->unwindCodeSlot];
            memcpy(pHeader, &func->unwindHeader, offsetof(UNWIND_INFO, UnwindCode));

            unwindCodeBytes = sizeof(func->unwindCodes) - func->unwindCodeSlot;
        }
    }

    const bool isColdCode = !isHotCode;
    eeReserveUnwindInfo(isFunclet, isColdCode, unwindCodeBytes);
}

//------------------------------------------------------------------------
// Compiler::unwindEmit: Report all the unwind information to the VM.
//
// Arguments:
//    pHotCode  - Pointer to the beginning of the memory with the function and funclet hot  code.
//    pColdCode - Pointer to the beginning of the memory with the function and funclet cold code.
//
void Compiler::unwindEmit(void* pHotCode, void* pColdCode)
{
    assert(!GetEmitter()->emitGeneratingPrologOrFuncletProlog());
    assert(!GetEmitter()->emitGeneratingEpilogOrFuncletEpilog());

    for (FuncInfoDsc* const func : Funcs())
    {
        unwindEmitFunc(func, pHotCode, pColdCode);
    }
}

//------------------------------------------------------------------------
// Compiler::unwindEmitFuncHelper: Report the unwind information to the VM for a
// given main function or funclet, for either the hot or cold section.
//
// Arguments:
//    func      - The main function or funclet to reserve unwind info for.
//    pHotCode  - Pointer to the beginning of the memory with the function and funclet hot  code.
//    pColdCode - Pointer to the beginning of the memory with the function and funclet cold code.
//                Ignored if 'isHotCode' is true.
//    isHotCode - 'true' to report the hot section, 'false' to report the cold section.
//
void Compiler::unwindEmitFuncHelper(FuncInfoDsc* func, void* pHotCode, void* pColdCode, bool isHotCode)
{
    UNATIVE_OFFSET startOffset;
    UNATIVE_OFFSET endOffset;
    DWORD          unwindCodeBytes = 0;
    BYTE*          pUnwindBlock    = nullptr;

    if (isHotCode)
    {
        if (func->startLoc == nullptr)
        {
            startOffset = 0;
        }
        else
        {
            startOffset = func->startLoc->CodeOffset(GetEmitter());
        }

        if (func->endLoc == nullptr)
        {
            endOffset = info.compNativeCodeSize;
        }
        else
        {
            endOffset = func->endLoc->CodeOffset(GetEmitter());
        }
    }
    else
    {
        assert(fgFirstColdBlock != nullptr);

        if (func->coldStartLoc == nullptr)
        {
            startOffset = 0;
        }
        else
        {
            startOffset = func->coldStartLoc->CodeOffset(GetEmitter());
        }

        if (func->coldEndLoc == nullptr)
        {
            endOffset = info.compNativeCodeSize;
        }
        else
        {
            endOffset = func->coldEndLoc->CodeOffset(GetEmitter());
        }
    }

    if (isHotCode || (func->funKind != FUNC_ROOT))
    {
#ifdef UNIX_AMD64_ABI
        if (generateCFIUnwindCodes())
        {
            DWORD size = (DWORD)func->cfiCodes->size();
            if (size > 0)
            {
                unwindCodeBytes = size * sizeof(CFI_CODE);
                pUnwindBlock    = (BYTE*)&(*func->cfiCodes)[0];
            }
        }
        else
#endif // UNIX_AMD64_ABI
        {
            unwindCodeBytes = sizeof(func->unwindCodes) - func->unwindCodeSlot;

#ifdef DEBUG
            UNWIND_INFO* pUnwindInfo = (UNWIND_INFO*)(&func->unwindCodes[func->unwindCodeSlot]);
            DWORD        unwindCodeBytesSpecified =
                offsetof(UNWIND_INFO, UnwindCode) +
                pUnwindInfo->CountOfUnwindCodes * sizeof(UNWIND_CODE); // This is what the unwind codes themselves say;
                                                                       // it better match what we tell the VM.
            assert(unwindCodeBytes == unwindCodeBytesSpecified);
#endif // DEBUG

            pUnwindBlock = &func->unwindCodes[func->unwindCodeSlot];
        }
    }

#ifdef DEBUG
    if (opts.dspUnwind)
    {
#ifdef UNIX_AMD64_ABI
        if (generateCFIUnwindCodes())
        {
            DumpCfiInfo(isHotCode, startOffset, endOffset, unwindCodeBytes, (const CFI_CODE* const)pUnwindBlock);
        }
        else
#endif // UNIX_AMD64_ABI
        {
            DumpUnwindInfo(isHotCode, startOffset, endOffset, (const UNWIND_INFO* const)pUnwindBlock);

            // Dump V3 once per function or funclet, alongside the V1 information that has a body:
            // the cold section of a split main function has none.
            if (unwindV3Enabled() && (pUnwindBlock != nullptr))
            {
                unwindDumpV3(func, startOffset, endOffset);
            }
        }
    }
#endif // DEBUG

    // Adjust for cold or hot code:
    // 1. The VM doesn't want the cold code pointer unless this is cold code.
    // 2. The startOffset and endOffset need to be from the base of the hot section for hot code
    //    and from the base of the cold section for cold code

    if (isHotCode)
    {
#ifdef DEBUG
        if (JitConfig.JitFakeProcedureSplitting() && (fgFirstColdBlock != nullptr))
        {
            assert(endOffset <= info.compNativeCodeSize);
        }
        else
#endif // DEBUG
        {
            assert(endOffset <= info.compTotalHotCodeSize);
        }

        pColdCode = nullptr;
    }
    else
    {
        assert(startOffset >= info.compTotalHotCodeSize);
        startOffset -= info.compTotalHotCodeSize;
        endOffset -= info.compTotalHotCodeSize;
    }

    eeAllocUnwindInfo((BYTE*)pHotCode, (BYTE*)pColdCode, startOffset, endOffset, unwindCodeBytes, pUnwindBlock,
                      (CorJitFuncKind)func->funKind);
}

//------------------------------------------------------------------------
// Compiler::unwindEmitFunc: Report the unwind information to the VM for a
// given main function or funclet. Reports the hot section, then the cold
// section if necessary.
//
// Arguments:
//    func      - The main function or funclet to reserve unwind info for.
//    pHotCode  - Pointer to the beginning of the memory with the function and funclet hot  code.
//    pColdCode - Pointer to the beginning of the memory with the function and funclet cold code.
//
void Compiler::unwindEmitFunc(FuncInfoDsc* func, void* pHotCode, void* pColdCode)
{
    // Verify that the JIT enum is in sync with the JIT-EE interface enum
    static_assert(FUNC_ROOT == (FuncKind)CORJIT_FUNC_ROOT);
    static_assert(FUNC_HANDLER == (FuncKind)CORJIT_FUNC_HANDLER);
    static_assert(FUNC_FILTER == (FuncKind)CORJIT_FUNC_FILTER);

#ifdef DEBUG
    // If fake-splitting, treat all unwind info as hot.
    if (JitConfig.JitFakeProcedureSplitting())
    {
        unwindEmitFuncHelper(func, pHotCode, pColdCode, true);
        return;
    }
#endif // DEBUG

    if (func->funKind == FUNC_ROOT)
    {
        unwindEmitFuncHelper(func, pHotCode, pColdCode, true);

        // If the function's main body is split, reserve unwind info of size 0 for the cold section.
        // If only funclets are cold, the main body is hot, so don't make a second call.
        const bool isFunctionSplit = ((fgFirstColdBlock != nullptr) && (fgFirstColdBlock != fgFirstFuncletBB));
        if (isFunctionSplit)
        {
            unwindEmitFuncHelper(func, pHotCode, pColdCode, false);
        }
    }
    else
    {
        // Make only one call for funclets.
        // If function is split and has EH, the funclets will be cold.
        const bool isFuncletHot = (fgFirstColdBlock == nullptr);
        unwindEmitFuncHelper(func, pHotCode, pColdCode, isFuncletHot);
    }
}

#endif // TARGET_AMD64
