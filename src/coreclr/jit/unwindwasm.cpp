// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "jitpch.h"
#ifdef _MSC_VER
#pragma hdrstop
#endif

#ifndef TARGET_WASMARCH
#error "This should be included only for Wasm"
#endif // TARGET_WASMARCH

static uint64_t EncodeWasmUnwindInfo(unsigned frameSizeInUnits, unsigned virtualIPCountInUnits)
{
    constexpr unsigned MaxUnwindFieldValue = 0xFFFFFF;
    if ((frameSizeInUnits > MaxUnwindFieldValue) || (virtualIPCountInUnits > MaxUnwindFieldValue))
    {
        IMPL_LIMITATION("Wasm unwind frame size or virtual IP count exceeds 24 bits");
    }

    return (frameSizeInUnits & 0xF) | ((virtualIPCountInUnits & 0xF) << 4) | ((frameSizeInUnits & 0xF0) << 4) |
           ((virtualIPCountInUnits & 0xF0) << 8) | (static_cast<uint64_t>(frameSizeInUnits >> 8) << 16) |
           (static_cast<uint64_t>(virtualIPCountInUnits >> 8) << 32);
}

void Compiler::unwindBegProlog()
{
}

void Compiler::unwindEndProlog()
{
}

//------------------------------------------------------------------------
// Compiler::unwindAllocStack: account for stack pointer movement in the prolog.
//
// Arguments:
//    size - The amount of stack space to allocate.
//
void Compiler::unwindAllocStack(unsigned size)
{
    FuncInfoDsc* const func = funCurrentFunc();
    assert(func != nullptr);
    func->funWasmFrameSize += size;
}

//------------------------------------------------------------------------
// Compiler::unwindReserveFunc: Reserve the unwind information from the VM for a
// given main function or funclet.
//
// Arguments:
//    func - The main function or funclet to reserve unwind info for.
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
// Compiler::unwindReserveFunc: Reserve the unwind information from the VM for
//  the main function or funclet.
//
// Arguments:
//    func      - The main function or funclet to reserve unwind info for.
//
void Compiler::unwindReserveFunc(FuncInfoDsc* func)
{
    bool isFunclet  = func->IsFunclet();
    bool isColdCode = false;
    assert(func->endVirtualIP > func->startVirtualIP);
    assert(func->endVirtualIP - func->startVirtualIP >= 2);
    assert((func->funWasmFrameSize % STACK_ALIGN) == 0);
    ULONG encodedSize = emitter::SizeOfULEB128(
        EncodeWasmUnwindInfo(func->funWasmFrameSize / STACK_ALIGN, func->endVirtualIP - func->startVirtualIP));

    eeReserveUnwindInfo(isFunclet, isColdCode, encodedSize);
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
// Compiler::unwindEmitFunc: Report the unwind information to the VM for
//    the main function or funclet.
//
// Arguments:
//    func      - The main function or funclet to report unwind info for.
//    pHotCode  - Pointer to the beginning of the memory with the function and funclet hot  code.
//    pColdCode - Pointer to the beginning of the memory with the function and funclet cold code.
//
// Notes:
//   For Wasm the unwind extent describes the entire span of Wasm code for the method or funclet,
//   and the virtual IP "length" for the method or funclet.
//
void Compiler::unwindEmitFunc(FuncInfoDsc* func, void* pHotCode, void* pColdCode)
{
    UNATIVE_OFFSET startOffset = func->startLoc->CodeOffset(GetEmitter());
    UNATIVE_OFFSET endOffset   = func->endLoc->CodeOffset(GetEmitter());

    // Wasm does not have cold code.
    //
    pColdCode = nullptr;

    // Interleave the frame size in 16-byte units and virtual IP count in 2-IP units into one ULEB128.
    //
    uint8_t buffer[10];
    size_t  index = 0;
    assert(func->endVirtualIP > func->startVirtualIP);
    assert(func->endVirtualIP - func->startVirtualIP >= 2);
    assert((func->funWasmFrameSize % STACK_ALIGN) == 0);
    index += GetEmitter()->emitOutputULEB128(buffer + index,
                                             EncodeWasmUnwindInfo(func->funWasmFrameSize / STACK_ALIGN,
                                                                  func->endVirtualIP - func->startVirtualIP));
    assert(index <= sizeof(buffer));

    JITDUMP("Unwind info for %s %u: VIP range [%u, %u); frame size %u\n", func->IsFunclet() ? "funclet" : "main",
            func->GetFuncletIdx(this), func->startVirtualIP, func->endVirtualIP, func->funWasmFrameSize);

    eeAllocUnwindInfo((BYTE*)pHotCode, (BYTE*)pColdCode, startOffset, endOffset, (ULONG)index, (BYTE*)&buffer,
                      (CorJitFuncKind)func->funKind);
}
