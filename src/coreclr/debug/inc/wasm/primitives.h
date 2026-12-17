// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
//*****************************************************************************
// File: primitives.h
//

//
// Platform-specific debugger primitives
//
//*****************************************************************************

#ifndef PRIMITIVES_H_
#define PRIMITIVES_H_

inline CORDB_ADDRESS GetPatchEndAddr(CORDB_ADDRESS patchAddr)
{
    PORTABILITY_ASSERT("The function is not implemented on wasm");
    return patchAddr;
}

typedef const BYTE                  CORDB_ADDRESS_TYPE;
typedef DPTR(CORDB_ADDRESS_TYPE)    PTR_CORDB_ADDRESS_TYPE;

//This is an abstraction to keep x86/ia64 patch data separate
#define PRD_TYPE                               USHORT

#define MAX_INSTRUCTION_LENGTH 2 // update once we have codegen

#define CORDbg_BREAK_INSTRUCTION_SIZE 1
#define CORDbg_BREAK_INSTRUCTION 0 // unreachable intruction

inline bool PRDIsEmpty(PRD_TYPE p1)
{
    LIMITED_METHOD_CONTRACT;

    return p1 == 0;
}

#ifdef FEATURE_COOPERATIVE_BROWSER_DEBUGGER
inline void InitializePRD(PRD_TYPE* instruction)
{
    *instruction = 0;
}

inline void InitializePRDToBreakInst(PRD_TYPE* instruction)
{
    *instruction = CORDbg_BREAK_INSTRUCTION;
}

inline BOOL CompareControlRegisters(const DT_CONTEXT* first, const DT_CONTEXT* second)
{
    return first->InterpreterIP == second->InterpreterIP &&
        first->InterpreterSP == second->InterpreterSP &&
        first->InterpreterFP == second->InterpreterFP &&
        first->InterpreterWalkFramePointer == second->InterpreterWalkFramePointer;
}

inline LPVOID CORDbgGetIP(DT_CONTEXT* context)
{
    return reinterpret_cast<LPVOID>(context->InterpreterIP);
}

inline LPVOID CORDbgGetSP(const DT_CONTEXT* context)
{
    return reinterpret_cast<LPVOID>(context->InterpreterSP);
}

inline LPVOID CORDbgGetFP(const DT_CONTEXT* context)
{
    return reinterpret_cast<LPVOID>(context->InterpreterFP);
}

inline void CORDbgSetIP(DT_CONTEXT* context, LPVOID ip)
{
    context->InterpreterIP = reinterpret_cast<uintptr_t>(ip);
}

inline void CORDbgSetSP(DT_CONTEXT* context, LPVOID sp)
{
    context->InterpreterSP = reinterpret_cast<uintptr_t>(sp);
}

inline void CORDbgSetFP(DT_CONTEXT* context, LPVOID fp)
{
    context->InterpreterFP = reinterpret_cast<uintptr_t>(fp);
}

inline CorDebugRegister ConvertRegNumToCorDebugRegister(ICorDebugInfo::RegNum reg)
{
    switch (reg)
    {
    case ICorDebugInfo::REGNUM_SP:
        return REGISTER_STACK_POINTER;
    case ICorDebugInfo::REGNUM_FP:
        return REGISTER_FRAME_POINTER;
    default:
        return REGISTER_INSTRUCTION_POINTER;
    }
}

inline void CORDbgAdjustPCForBreakInstruction(DT_CONTEXT*)
{
    // The interpreter reports the breakpoint opcode's address, not the next instruction.
}

inline void SetSSFlag(DT_CONTEXT*)
{
    PORTABILITY_ASSERT("Wasm interpreter stepping uses bytecode patches");
}

inline void UnsetSSFlag(DT_CONTEXT*)
{
}

inline bool IsSSFlagEnabled(const DT_CONTEXT*)
{
    return false;
}
#endif // FEATURE_COOPERATIVE_BROWSER_DEBUGGER

#endif
