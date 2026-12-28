// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "jitpch.h"
#ifdef _MSC_VER
#pragma hdrstop
#endif

#include <inttypes.h>
#include "codegen.h"

// clang-format off
/*static*/ const BYTE CodeGenInterface::instInfo[] =
{
    #define INST(id, nm, info, fmt, opcode         ) info,
    #define INST2(id, nm, info, fmt, prefix, opcode) info,
    #include "instrs.h"
};
// clang-format on

bool isValidSimdElemSize(unsigned elemSize)
{
    // Valid SIMD configurations are i8x16, i16x8, i32x4, i64x2, f32x4, f64x2
    return (elemSize == 1) || (elemSize == 2) || (elemSize == 4) || (elemSize == 8);
}

// --------------------------------------------------------------------------------------------------
// isValidVectorIndex - returns true if the specified index is valid for the given SIMD element size
// Arguments:
//  elemSize - element size in bytes (1, 2, 4, or 8)
//  index    - the index to validate

bool emitter::isValidVectorIndex(uint8_t elemSize, uint8_t index)
{
    assert(isValidSimdElemSize(elemSize));

    bool isValid = false;
    switch (elemSize)
    {
        case 1:
            isValid = (index < 16);
            break;
        case 2:
            isValid = (index < 8);
            break;
        case 4:
            isValid = (index < 4);
            break;
        case 8:
            isValid = (index < 2);
            break;
        default:
            unreached();
    }

    return isValid;
}

void emitter::emitIns(instruction ins)
{
    // "x + c" or "x - c" encodes shorter as "x - (-c)" or "x + (-c)" when -c needs fewer SLEB128 bytes than c
    // (e.g. c == 64). That only happens for some positive constants, so negating cannot overflow.
    //
    const bool isI32AddSub = (ins == INS_i32_add) || (ins == INS_i32_sub);
    const bool isI64AddSub = (ins == INS_i64_add) || (ins == INS_i64_sub);
    if ((isI32AddSub || isI64AddSub) && m_compiler->opts.OptimizationEnabled() && emitCanPeepholeLastIns() &&
        (emitLastIns->idIns() == (isI32AddSub ? INS_i32_const : INS_i64_const)) && !emitLastIns->idIsCnsReloc())
    {
        const cnsval_ssize_t cns = emitGetInsSC(emitLastIns);
        if ((cns > 0) && (SizeOfSLEB128(-cns) < SizeOfSLEB128(cns)))
        {
            JITDUMP("\n -- rewriting '%s %lld' as '%s %lld'.\n",
                    (ins == INS_i32_add || ins == INS_i64_add) ? "add" : "sub", (long long)cns,
                    (ins == INS_i32_add || ins == INS_i64_add) ? "sub" : "add", (long long)-cns);

            const unsigned oldSize = emitLastIns->idCodeSize();
            if (emitLastIns->idIsLargeCns())
            {
                ((instrDescCns*)emitLastIns)->idcCnsVal = -cns;
            }
            else
            {
                emitLastIns->idSmallCns(-cns);
            }

            const unsigned savedSize = oldSize - emitLastIns->idCodeSize();
            if (emitLastInsIG == emitCurIG)
            {
                emitCurIGsize -= savedSize;
            }
            else
            {
                emitLastInsIG->igSize -= static_cast<unsigned short>(savedSize);
            }
            emitLastInsIG->igFlags |= IGF_UPD_ISZ;

            switch (ins)
            {
                case INS_i32_add:
                    ins = INS_i32_sub;
                    break;
                case INS_i32_sub:
                    ins = INS_i32_add;
                    break;
                case INS_i64_add:
                    ins = INS_i64_sub;
                    break;
                default:
                    ins = INS_i64_add;
                    break;
            }
        }
    }

    instrDesc* id  = emitNewInstrSmall(EA_8BYTE);
    insFormat  fmt = emitInsFormat(ins);
    id->idIns(ins);
    id->idInsFmt(fmt);

    dispIns(id);
    appendToCurIG(id);
}

//------------------------------------------------------------------------
// emitIns_BlockTy: Emit a block instruction with simple type signature
//
// Arguments:
//   ins        - instruction to emit
//   valType    - type of object left on the stack at block end (for the block sig),
//                with WasmValueType::Invalid representing no object left on the stack.
//   branchHint - for `if`, whether its condition is likely to be true
//
void emitter::emitIns_BlockTy(instruction ins, WasmValueType valType, WasmBranchHint branchHint)
{
    assert((branchHint == WasmBranchHint::None) || (ins == INS_if));
    emitIns_I(ins, EA_4BYTE, (cnsval_ssize_t)valType);
    assert(emitLastIns->idIns() == ins);
    emitLastIns->idSetWasmBranchHint(branchHint);
}

//------------------------------------------------------------------------
// emitIns_I: Emit an instruction with an immediate operand.
//
// Arguments:
//   ins      - instruction to emit
//   attr     - emit attributes
//   imm      - immediate value
//   isLastUse - whether this local.get is the last use of the stored value
//   lclNum   - local variable number for register-local disassembly annotations
//
void emitter::emitIns_I(instruction ins, emitAttr attr, cnsval_ssize_t imm, bool isLastUse, unsigned lclNum)
{
    assert(!isLastUse || (ins == INS_local_get));
    assert((lclNum == BAD_VAR_NUM) || (ins == INS_local_get) || (ins == INS_local_set) || (ins == INS_local_tee));

    if (((ins == INS_local_get) || (ins == INS_local_set)) && m_compiler->opts.OptimizationEnabled() &&
        emitCanPeepholeLastIns())
    {
        const instruction prevIns  = emitLastIns->idIns();
        const bool        selfCopy = (prevIns == INS_local_get) && (ins == INS_local_set);
        const bool        setGet   = (prevIns == INS_local_set) && (ins == INS_local_get);

        if ((selfCopy || setGet) && (emitGetInsSC(emitLastIns) == imm))
        {
            if ((selfCopy || isLastUse) && (emitLastInsIG == emitCurIG))
            {
                JITDUMP("\n -- eliding '%s %d; %s %d'.\n", codeGen->genInsName(prevIns), static_cast<int>(imm),
                        codeGen->genInsName(ins), static_cast<int>(imm));
                unsigned size = emitLastIns->idCodeSize();
                // Preserve instruction positions already captured for debug and GC information.
                emitLastIns->idIns(INS_nop);
                emitLastIns->idInsFmt(IF_NONE);
                emitCurIGsize -= size;
                emitCurIG->igFlags |= IGF_UPD_ISZ;
                return;
            }

            if (setGet)
            {
                JITDUMP(
                    "\n -- rewriting 'local.set %d' as 'local.tee %d' since it is followed by a get of the same local.\n",
                    static_cast<int>(imm), static_cast<int>(imm));
                emitLastIns->idIns(INS_local_tee);
                return;
            }
        }
    }

    instrDesc* id  = emitNewInstrSC(attr, imm);
    insFormat  fmt = emitInsFormat(ins);

    id->idIns(ins);
    id->idInsFmt(fmt);

    if (m_debugInfoSize > 0)
    {
        id->idDebugOnlyInfo()->idLclNum = lclNum;
    }

    dispIns(id);
    appendToCurIG(id);
}

//------------------------------------------------------------------------
// emitIns_J: Emit a jump instruction with an immediate operand.
//
// Arguments:
//   ins         - instruction to emit
//   attr        - emit attributes
//   imm         - immediate value (depth in control flow stack)
//   targetBlock - block at that depth (may be null, in the case of jump table which doesn't target a real block)
//
void emitter::emitIns_J(
    instruction ins, emitAttr attr, cnsval_ssize_t imm, BasicBlock* targetBlock, WasmBranchHint branchHint)
{
    // Double eqz normalizes an i32 to 0/1, which br_if does not need.
    if ((ins == INS_br_if) && m_compiler->opts.OptimizationEnabled() && emitCanPeepholeLastIns() &&
        (emitLastIns->idIns() == INS_i32_eqz))
    {
        insGroup*  prevIG = emitLastInsIG;
        instrDesc* prev   = emitLastIns;
        if (emitPrevID(prevIG, prev) && isInsIGSafeForPeepholeOptimization(prevIG, emitLastInsIG) &&
            (prev->idIns() == INS_i32_eqz))
        {
            // Keep descriptors so captured instruction positions remain valid.
            auto elide = [this](insGroup* ig, instrDesc* id) {
                unsigned short size = static_cast<unsigned short>(id->idCodeSize());
                if (ig == emitCurIG)
                {
                    emitCurIGsize -= size;
                }
                else
                {
                    ig->igSize -= size;
                }
                ig->igFlags |= IGF_UPD_ISZ;
                id->idIns(INS_nop);
                id->idInsFmt(IF_NONE);
            };

            JITDUMP("\n -- eliding 'i32.eqz; i32.eqz' before 'br_if'.\n");
            elide(prevIG, prev);
            elide(emitLastInsIG, emitLastIns);
        }
    }

    instrDesc* id  = emitNewInstrSC(attr, imm);
    insFormat  fmt = emitInsFormat(ins);

    assert((branchHint == WasmBranchHint::None) || (ins == INS_br_if));
    id->idIns(ins);
    id->idInsFmt(fmt);
    id->idSetWasmBranchHint(branchHint);

    if (m_debugInfoSize > 0 && targetBlock != nullptr)
    {
        id->idDebugOnlyInfo()->idTargetBlock = targetBlock;
    }

    dispIns(id);
    appendToCurIG(id);
}

//------------------------------------------------------------------------
// emitIns_S: Emit an instruction with a stack offset immediate.
//
void emitter::emitIns_S(instruction ins, emitAttr attr, int varx, int offs)
{
    bool FPBased;
    int  lclOffset = m_compiler->lvaFrameAddress(varx, &FPBased);
    int  offset    = lclOffset + offs;
    noway_assert(offset >= 0); // WASM address modes are unsigned.

    instrDesc* id  = emitNewInstrSC(attr, offset);
    insFormat  fmt = emitInsFormat(ins);

    id->idIns(ins);
    id->idInsFmt(fmt);

    if (m_debugInfoSize > 0)
    {
        id->idDebugOnlyInfo()->idLclNum    = (unsigned)varx;
        id->idDebugOnlyInfo()->idLclOffset = (unsigned)offs;
    }

    dispIns(id);
    appendToCurIG(id);
}

void emitter::emitIns_R(instruction ins, emitAttr attr, regNumber reg)
{
    unreached();
}

void emitter::emitIns_R_I(instruction ins, emitAttr attr, regNumber reg, cnsval_ssize_t imm)
{
    unreached();
}

void emitter::emitIns_Mov(instruction ins, emitAttr attr, regNumber dstReg, regNumber srcReg, bool canSkip)
{
    unreached();
}

void emitter::emitIns_R_R(instruction ins, emitAttr attr, regNumber reg1, regNumber reg2)
{
    unreached();
}

void emitter::emitIns_S_R(instruction ins, emitAttr attr, regNumber ireg, int varx, int offs)
{
    unreached();
}

bool emitter::emitInsIsStore(instruction ins)
{
    unreached();
}

//------------------------------------------------------------------------
// emitImageBase: Emit the module base (imageBase global) onto the stack.
//
void emitter::emitImageBase()
{
    assert(!m_compiler->IsNativeAot());
    emitIns_I(INS_global_get, EA_HANDLE_CNS_RELOC,
              (cnsval_ssize_t)(size_t)m_compiler->eeGetWasmWellKnownGlobals()->imageBase);
}

//------------------------------------------------------------------------
// emitAddressConstant: Emit a memory address constant, like an indirection cell.
// NativeAOT uses linker-relocated absolute addresses; R2R adds the module base.
void emitter::emitAddressConstant(void* address)
{
    if (!m_compiler->IsNativeAot())
    {
        emitImageBase();
    }
    emitIns_I((TARGET_POINTER_SIZE == 8) ? INS_i64_const_address : INS_i32_const_address,
              EA_SET_FLG(EA_PTRSIZE, EA_CNS_RELOC_FLG), (cnsval_ssize_t)address);
    if (!m_compiler->IsNativeAot())
    {
        emitIns((TARGET_POINTER_SIZE == 8) ? INS_i64_add : INS_i32_add);
    }
}

//------------------------------------------------------------------------
// emitIns_MemargAddress: Emit a load or store whose memarg offset is a relocated address constant.
//
// Arguments:
//   ins     - the load or store instruction
//   attr    - emit attributes
//   address - the relocatable address constant
//
// Notes:
//   The memory-address base (zero for NativeAOT, image base for R2R) must already be on the stack.
//   This folds the addition that emitAddressConstant would otherwise emit into the memarg offset.
//   The memarg offset is always a relocation, never a raw address, so the caller must only reach here
//   when relocating.
//
void emitter::emitIns_MemargAddress(instruction ins, emitAttr attr, void* address)
{
    assert(emitInsFormat(ins) == IF_MEMARG);
    assert(m_compiler->opts.compReloc);
    emitIns_I(ins, EA_SET_FLG(attr, EA_CNS_RELOC_FLG), (cnsval_ssize_t)address);
}

void emitter::emitFuncletAddressConstant(cnsval_ssize_t funcletId)
{
    // NativeAOT uses absolute table indices; R2R adds the module's table base.
    if (!m_compiler->IsNativeAot())
    {
        emitIns_I(INS_global_get, EA_HANDLE_CNS_RELOC,
                  (cnsval_ssize_t)(size_t)m_compiler->eeGetWasmWellKnownGlobals()->tableBase);
    }
    emitIns_I((TARGET_POINTER_SIZE == 8) ? INS_i64_const_funcletptr : INS_i32_const_funcletptr, EA_PTRSIZE, funcletId);
    if (!m_compiler->IsNativeAot())
    {
        emitIns((TARGET_POINTER_SIZE == 8) ? INS_i64_add : INS_i32_add);
    }
}

//------------------------------------------------------------------------
// emitDataOffsetConstant: Emit a constant whose value is the linear-memory
// address of an entry in this method's JIT-emitted data (constants) section.
//
// The encoding mirrors emitAddressConstant. At output time the reloc target is resolved to the host
// pointer of the data section entry, which crossgen2 maps to the per-method
// read-only data symbol + offset.
//
// Arguments:
//    dataOffs - JIT data section offset of the entry (from
//               Compiler::eeGetJitDataOffs / emitter::emitDataGenBeg).
//
void emitter::emitDataOffsetConstant(UNATIVE_OFFSET dataOffs)
{
    if (!m_compiler->IsNativeAot())
    {
        emitImageBase();
    }

    instrDesc* id = emitNewInstrSC(EA_SET_FLG(EA_PTRSIZE, EA_CNS_RELOC_FLG), (cnsval_ssize_t)dataOffs);
    id->idIns((TARGET_POINTER_SIZE == 8) ? INS_i64_const_dataoffs : INS_i32_const_dataoffs);
    id->idInsFmt(IF_DATAOFFS);
    dispIns(id);
    appendToCurIG(id);

    if (!m_compiler->IsNativeAot())
    {
        emitIns((TARGET_POINTER_SIZE == 8) ? INS_i64_add : INS_i32_add);
    }
}

/*****************************************************************************
 *
 *  Add a call instruction (direct or indirect).
 *
 * Unless callType is EC_FUNC_TOKEN, addr needs to be null.
 *
 */

void emitter::emitIns_Call(const EmitCallParams& params)
{
    /* Sanity check the arguments depending on callType */

    assert(params.callType < EC_COUNT);
    assert((params.callType == EC_FUNC_TOKEN) || (params.addr == nullptr));

    assert(params.wasmSignature != nullptr);

    /*
        We need to allocate the appropriate instruction descriptor based
        on whether this is a direct/indirect call, and whether we need to
        record an updated set of live GC variables.
     */
    instrDesc* id = nullptr;

    instruction ins;

    switch (params.callType)
    {
        case EC_FUNC_TOKEN:
            if (m_compiler->eeGetRelocTypeHint(params.addr) == CorInfoReloc::WASM_DEFERRED_CALL)
            {
                ins = params.isJump ? INS_deferred_return_call : INS_deferred_call;
                id  = emitNewInstrCns(EA_HANDLE_CNS_RELOC, reinterpret_cast<cnsval_ssize_t>(params.addr));
                id->idIns(ins);
                id->idInsFmt(IF_DEFERRED_CALL);
                id->idAddr()->iiaWasmSignature = params.wasmSignature;
                break;
            }
            ins = params.isJump ? INS_return_call : INS_call;
            id  = emitNewInstrSC(EA_HANDLE_CNS_RELOC, (cnsval_ssize_t)params.addr);
            id->idIns(ins);
            id->idInsFmt(IF_FUNCIDX);
            break;
        case EC_INDIR_R:
            ins = params.isJump ? INS_return_call_indirect : INS_call_indirect;
            id  = emitNewInstrSC(EA_HANDLE_CNS_RELOC, (cnsval_ssize_t)(void*)params.wasmSignature);
            id->idIns(ins);
            id->idInsFmt(IF_CALL_INDIRECT);
            break;
        default:
            unreached();
    }

    if (m_debugInfoSize > 0)
    {
        INDEBUG(id->idDebugOnlyInfo()->idCallSig = params.sigInfo);
        id->idDebugOnlyInfo()->idMemCookie = (size_t)params.methHnd; // method token
        id->idDebugOnlyInfo()->idFlags     = GTF_ICON_METHOD_HDL;
    }

    dispIns(id);
    appendToCurIG(id);
}

//------------------------------------------------------------------------
// GetWasmArgsCount: Get WASM argument count for the method or a funclet.
//
// Arguments:
//    compiler - The compiler object
//
// Return Value:
//    The number of arguments in the WASM signature of the method or funclet being compiled.
//
static unsigned GetWasmArgsCount(Compiler* compiler)
{
    if (compiler->funCurrentFunc()->funKind == FUNC_ROOT)
    {
        unsigned count = 0;
        for (unsigned argLclNum = 0; argLclNum < compiler->info.compArgsCount; argLclNum++)
        {
            const ABIPassingInformation& abiInfo = compiler->lvaGetParameterABIInfo(argLclNum);
            for (const ABIPassingSegment& segment : abiInfo.Segments())
            {
                count = max(count, WasmRegToIndex(segment.GetRegister()) + 1);
            }
        }
        return count;
    }
    else
    {
        EHblkDsc* const ehDsc = compiler->ehGetDsc(compiler->funCurrentFunc()->funEHIndex);
        return ehDsc->HasCatchHandler() ? 3 : 2;
    }
}

//-----------------------------------------------------------------------------
// emitNewInstrLclVarDecl: Construct an instrDesc corresponding to a wasm local
// declaration.
//
// Arguments:
//   attr        - emit attributes
//   localCount  - the count of locals in this declaration
//   type        - the type of local in the declaration
//   lclOffset   - used to provide the starting index of this local
//
// Notes:
//   `lclOffset` is stored as debug info attached to the instruction,
//    so the offset will only be used if m_debugInfoSize > 0
emitter::instrDesc* emitter::emitNewInstrLclVarDecl(emitAttr      attr,
                                                    unsigned int  localCount,
                                                    WasmValueType type,
                                                    int           lclOffset)
{
    instrDescLclVarDecl* id = static_cast<instrDescLclVarDecl*>(emitAllocAnyInstr(sizeof(instrDescLclVarDecl), attr));
    id->idLclCnt(localCount);
    id->idLclType(type);

    if (m_debugInfoSize > 0)
    {
        id->idDebugOnlyInfo()->lclBaseIndex = GetWasmArgsCount(m_compiler) + lclOffset;
    }

    return id;
}

//-----------------------------------------------------------------------------------
// emitIns_I_Ty: Emit an instruction for a local variable declaration, encoding both
// a count (immediate) and a value type. This is specifically used for local variable
// declarations that require both the number of locals and their type to be encoded.
//
// Arguments:
//   ins      - instruction to emit
//   imm      - immediate value (local count)
//   valType  - value type of the local variable
//   offs     - local variable offset (= count of preceding locals) for debug info,
//              only includes locals declared explicitly (not args)
//
void emitter::emitIns_I_Ty(instruction ins, unsigned int imm, WasmValueType valType, int offs)
{
    instrDesc* id  = emitNewInstrLclVarDecl(EA_8BYTE, imm, valType, offs);
    insFormat  fmt = emitInsFormat(ins);

    id->idIns(ins);
    id->idInsFmt(fmt);

    dispIns(id);
    appendToCurIG(id);
}

//-----------------------------------------------------------------------------
// emitNewInstrValTypeImm: Construct an instrDesc corresponding to an instruction
//    with a simple type sig and immediate, like try_table
//
// Arguments:
//   attr        - emit attributes
//   type        - the simple sig type
//   imm         - the immediate operand
//
emitter::instrDesc* emitter::emitNewInstrValTypeImm(emitAttr attr, WasmValueType type, unsigned int imm)
{
    instrDescValTypeImm* id = static_cast<instrDescValTypeImm*>(emitAllocAnyInstr(sizeof(instrDescValTypeImm), attr));
    id->idValType(type);
    id->idImm(imm);

    return id;
}

//-----------------------------------------------------------------------------------
// emitIns_Ty_I: Emit an instruction for encoding both a value type and a count (immediate).
//    This is used for try_table.
//
// Arguments:
//   ins      - instruction to emit
//   valType  - sig for the try_table
//   imm      - immediate value (case count)

//
void emitter::emitIns_Ty_I(instruction ins, WasmValueType valType, unsigned int imm)
{
    instrDesc* id  = emitNewInstrValTypeImm(EA_8BYTE, valType, imm);
    insFormat  fmt = emitInsFormat(ins);

    id->idIns(ins);
    id->idInsFmt(fmt);

    dispIns(id);
    appendToCurIG(id);
}

WasmValueType emitter::emitGetLclVarDeclType(const instrDesc* id)
{
    assert(id->idIsLclVarDecl());
    return static_cast<const instrDescLclVarDecl*>(id)->lclType;
}

unsigned int emitter::emitGetLclVarDeclCount(const instrDesc* id)
{
    assert(id->idIsLclVarDecl());
    return static_cast<const instrDescLclVarDecl*>(id)->lclCnt;
}

WasmValueType emitter::emitGetValTypeImmType(const instrDesc* id)
{
    assert(id->idIsValTypeImm());
    return static_cast<const instrDescValTypeImm*>(id)->valType;
}

unsigned int emitter::emitGetValTypeImmImm(const instrDesc* id)
{
    assert(id->idIsValTypeImm());
    return static_cast<const instrDescValTypeImm*>(id)->imm;
}

const uint8_t* emitter::emitGetV128ImmValue(const instrDesc* id)
{
    assert(id->idIsV128Imm());
    return static_cast<const instrDescV128Imm*>(id)->v128Bytes;
}

uint8_t emitter::emitGetLaneImmValue(const instrDesc* id)
{
    if (id->idIsMemargLaneImm())
    {
        return static_cast<const instrDescMemargLane*>(id)->lane;
    }
    else if (id->idInsFmt() == IF_LANE)
    {
        cnsval_size_t lane = emitGetInsSC(id);
        assert(FitsIn<uint8_t>(lane));
        return static_cast<uint8_t>(lane);
    }
    else
    {
        unreached();
    }

    return 0;
}

//------------------------------------------------------------------------
// Packed SIMD instruction emit functions
//------------------------------------------------------------------------

//------------------------------------------------------------------------
// emitIns_V128Imm: Emit a packed SIMD instruction with a 16 byte vector immediate.
//
// Arguments:
//   ins   - instruction (currently used with INS_v128_const and INS_i8x16_shuffle)
//   bytes - pointer to 16 bytes of constant data
//
void emitter::emitIns_V128Imm(instruction ins, const uint8_t bytes[16])
{
    assert(bytes != nullptr);
    instrDescV128Imm* id  = static_cast<instrDescV128Imm*>(emitAllocAnyInstr(sizeof(instrDescV128Imm), EA_16BYTE));
    insFormat         fmt = emitInsFormat(ins);
    assert(fmt == IF_V128);

    id->idInsFmt(fmt);
    id->idIns(ins);
    id->idV128Const(bytes);

    dispIns(id);
    appendToCurIG(id);
}

//------------------------------------------------------------------------
// emitIns_Lane: Emit a SIMD extract/replace lane instruction.
//
// Arguments:
//   ins     - instruction (e.g., INS_i8x16_extract_lane_s)
//   laneIdx - lane index byte
//
void emitter::emitIns_Lane(instruction ins, uint8_t laneIdx)
{
    uint8_t elemSize = CodeGenInterface::instSimdElemSize(ins);

    // Add element width as an emit attribute
    emitAttr   attr = EA_ATTR(elemSize);
    instrDesc* id   = emitNewInstrSC(attr, laneIdx);
    insFormat  fmt  = emitInsFormat(ins);
    assert(fmt == IF_LANE);
    assert(isValidVectorIndex(elemSize, laneIdx));

    id->idInsFmt(fmt);
    id->idIns(ins);

    dispIns(id);
    appendToCurIG(id);
}

//------------------------------------------------------------------------
// emitIns_MemargLane: Emit a SIMD load/store lane instruction with memarg + lane index.
//
// Arguments:
//   ins     - instruction (e.g., INS_v128_load8_lane)
//   attr    - emit attribute indicating the memory access size
//   offset  - memory offset for the memarg
//   laneIdx - lane index byte
//
void emitter::emitIns_MemargLane(instruction ins, emitAttr attr, cnsval_ssize_t offset, uint8_t laneIdx)
{
    instrDescMemargLane* id  = static_cast<instrDescMemargLane*>(emitAllocAnyInstr(sizeof(instrDescMemargLane), attr));
    insFormat            fmt = emitInsFormat(ins);
    uint8_t              elemSize = CodeGenInterface::instSimdElemSize(ins);
    assert(fmt == IF_MEMARG_LANE);
    assert(offset >= 0);
    assert(isValidVectorIndex(elemSize, laneIdx));

    id->idInsFmt(fmt);
    id->idIns(ins);
    id->idcCnsVal = offset;
    id->idSetIsLargeCns();
    id->idLaneIdx(laneIdx);

    dispIns(id);
    appendToCurIG(id);
}

emitter::insFormat emitter::emitInsFormat(instruction ins)
{
    static_assert(IF_COUNT < 255);

    const static uint8_t insFormats[] = {
#define INST(id, nm, info, fmt, opcode)          fmt,
#define INST2(id, nm, info, fmt, prefix, opcode) fmt,
#include "instrs.h"
    };

    assert(ins < ArrLen(insFormats));
    assert((insFormats[ins] != IF_NONE));
    return static_cast<insFormat>(insFormats[ins]);
}

static unsigned GetInsOpcode(instruction ins)
{
    static const uint16_t insOpcodes[] = {
#define INST(id, nm, info, fmt, opcode)          static_cast<uint16_t>(opcode),
#define INST2(id, nm, info, fmt, prefix, opcode) static_cast<uint16_t>(opcode),
#include "instrs.h"
    };

    assert(ins < ArrLen(insOpcodes));
    return insOpcodes[ins];
}

static uint8_t GetOpcodePrefix(instruction ins)
{
    static const uint8_t prefix[] = {
#define INST(id, nm, info, fmt, opcode)          0,
#define INST2(id, nm, info, fmt, prefix, opcode) static_cast<uint8_t>(prefix),
#include "instrs.h"
    };

    assert(ins < ArrLen(prefix));
    return prefix[ins];
}

static bool HasOpcodePrefix(instruction ins)
{
    return GetOpcodePrefix(ins) != 0;
}

size_t emitter::emitSizeOfInsDsc(instrDesc* id) const
{
    if (emitIsSmallInsDsc(id))
    {
        return SMALL_IDSC_SIZE;
    }

    if (id->idIsMemargLaneImm())
    {
        return sizeof(instrDescMemargLane);
    }

    if (id->idIsV128Imm())
    {
        return sizeof(instrDescV128Imm);
    }

    if (id->idIsLargeCns())
    {
        assert(!id->idIsLargeDsp());
        assert(!id->idIsLargeCall());
        return sizeof(instrDescCns);
    }

    if (id->idIsLclVarDecl())
    {
        return sizeof(instrDescLclVarDecl);
    }

    if (id->idIsValTypeImm())
    {
        return sizeof(instrDescValTypeImm);
    }

    return sizeof(instrDesc);
}

unsigned emitter::emitGetAlignHintLog2(const instrDesc* id)
{
    // FIXME
    return 0;
}

unsigned emitter::SizeOfULEB128(uint64_t value)
{
    // bits_to_encode = (data != 0) ? 64 - CLZ(x) : 1 = 64 - CLZ(data | 1)
    // bytes = ceil(bits_to_encode / 7.0);            = (6 + bits_to_encode) / 7
    unsigned x = 6 + 64 - (unsigned)BitOperations::LeadingZeroCount(value | 1UL);
    // Division by 7 is done by (x * 37) >> 8 where 37 = ceil(256 / 7).
    // This works for 0 <= x < 256 / (7 * 37 - 256), i.e. 0 <= x <= 85.
    return (x * 37) >> 8;
}

unsigned emitter::SizeOfSLEB128(int64_t value)
{
    // The same as SizeOfULEB128 calculation but we have to account for the sign bit.
    unsigned x = 1 + 6 + 64 - (unsigned)BitOperations::LeadingZeroCount((uint64_t)(value ^ (value >> 63)) | 1UL);
    return (x * 37) >> 8;
}

uint8_t emitter::GetWasmValueTypeCode(WasmValueType type)
{
    // clang-format off
    static const uint8_t typecode_mapping[] = {
        0x00, // WasmValueType::Invalid = 0,
        0x7F, // WasmValueType::I32 = 1,
        0x7E, // WasmValueType::I64 = 2,
        0x7D, // WasmValueType::F32 = 3,
        0x7C, // WasmValueType::F64 = 4,
        0x7B, // WasmValueType::V128 = 5,
        0x69, // WasmValueType::ExnRef = 6;
    };
    static const int WASM_TYP_COUNT = ArrLen(typecode_mapping);
    static_assert(ArrLen(typecode_mapping) == (int)WasmValueType::Count);
    // clang-format on

    return typecode_mapping[static_cast<unsigned>(type)];
}

// R2R relocations encode image-relative offsets and indices, not native pointers.
// Keep their reserved width in sync with Relocation.cs.
static const unsigned PADDED_RELOC_SIZE = 5;

unsigned emitter::instrDesc::idCodeSize() const
{
    if (idInsFmt() == IF_NONE)
    {
        return 0;
    }

    unsigned int opcode = GetInsOpcode(idIns());

    unsigned size = HasOpcodePrefix(idIns()) ? 1 + SizeOfULEB128(opcode) : 1;
    switch (idInsFmt())
    {
        case IF_DEFERRED_CALL:
            size += 1 + 2 * PADDED_RELOC_SIZE;
            break;
        case IF_OPCODE:
            break;
        case IF_BLOCK:
            size += 1;
            break;
        case IF_RAW_ULEB128:
            assert(!idIsCnsReloc());
            size = SizeOfULEB128(emitGetInsSC(this));
            break;
        case IF_CODE_SIZE:
            assert(!idIsCnsReloc());
            size = PADDED_RELOC_SIZE;
            break;
        case IF_LOCAL_DECL:
        {
            assert(idIsLclVarDecl());
            uint8_t typeCode = GetWasmValueTypeCode(emitGetLclVarDeclType(this));
            size             = SizeOfULEB128(emitGetLclVarDeclCount(this)) + sizeof(typeCode);
            break;
        }
        case IF_FUNCIDX:
        case IF_ULEB128:
        case IF_GLOBALIDX:
            size += idIsCnsReloc() ? PADDED_RELOC_SIZE : SizeOfULEB128(emitGetInsSC(this));
            break;
        case IF_MEMADDR:
        case IF_FUNCPTR:
        case IF_SLEB128:
            size += idIsCnsReloc() ? PADDED_RELOC_SIZE : SizeOfSLEB128(emitGetInsSC(this));
            break;
        case IF_FUNCLETPTR:
        case IF_FUNCLETIDX:
        case IF_FRAMEIDENTITY:
            size += PADDED_RELOC_SIZE; // These operands are always emitted as relocations.
            break;
        case IF_DATAOFFS:
            size += PADDED_RELOC_SIZE; // data-section offsets are always emitted as relocations
            break;
        case IF_CALL_INDIRECT:
        {
            size += idIsCnsReloc() ? PADDED_RELOC_SIZE : SizeOfULEB128(emitGetInsSC(this));
            size += SizeOfULEB128(0);
            break;
        }
        case IF_F32:
            size += 4;
            break;
        case IF_F64:
            size += 8;
            break;
        case IF_MEMARG:
        {
            uint64_t align = emitGetAlignHintLog2(this);
            assert(align < 64); // spec says align > 2^6 produces a memidx for multiple memories.
            size += SizeOfULEB128(align);
            size += idIsCnsReloc() ? PADDED_RELOC_SIZE : SizeOfULEB128(emitGetInsSC(this));
            break;
        }
        case IF_MEMIDX_MEMIDX:
        {
            size += idIsCnsReloc() ? PADDED_RELOC_SIZE : SizeOfULEB128(emitGetInsSC(this));
            size += idIsCnsReloc() ? PADDED_RELOC_SIZE : SizeOfULEB128(emitGetInsSC(this));
            break;
        }
        case IF_TRY_TABLE:
        {
            size += 1;                                         // for the sig
            size += SizeOfULEB128(emitGetValTypeImmImm(this)); // for the case count
            break;
        }
        case IF_CATCH_DECL:
        {
            // no opcode, this is part of a try_table

            size = 1;                                  // catch kind
            size += PADDED_RELOC_SIZE;                 // catch type tag (RtlRestoreContext tag index)
            size += SizeOfULEB128(emitGetInsSC(this)); // control flow stack offset
            break;
        }
        case IF_V128:
            size += 16; // 16 raw bytes for the v128 constant
            break;
        case IF_LANE:
            size += 1; // 1 byte lane index
            break;
        case IF_MEMARG_LANE:
        {
            uint64_t align = emitGetAlignHintLog2(this);
            assert(align < 64); // spec says align > 2^6 produces a memidx for multiple memories.
            size += SizeOfULEB128(align);
            size += idIsCnsReloc() ? PADDED_RELOC_SIZE : SizeOfULEB128(emitGetInsSC(this));
            size += 1; // 1 byte lane index
            break;
        }
        default:
            unreached();
    }
    return size;
}

void emitter::emitSetShortJump(instrDescJmp* id)
{
    unreached();
}

size_t emitter::emitOutputULEB128(uint8_t* destination, uint64_t value)
{
    uint8_t* buffer = destination + writeableOffset;
    if (value >= 0x80)
    {
        int pos = 0;
        do
        {
            buffer[pos++] = (uint8_t)((value & 0x7F) | ((value >= 0x80) ? 0x80u : 0));
            value >>= 7;
        } while (value > 0);

        return pos;
    }
    else
    {
        buffer[0] = (uint8_t)value;
        return 1;
    }
}

size_t emitter::emitOutputULEB128Padded(uint8_t* destination, uint64_t value)
{
    uint8_t* buffer = destination + writeableOffset;
    unsigned i      = 0;

    for (; i < PADDED_RELOC_SIZE - 1; i++)
    {
        buffer[i] = (uint8_t)((value & 0x7F) | 0x80);
        value >>= 7;
    }

    buffer[i] = (uint8_t)value;

    return PADDED_RELOC_SIZE;
}

size_t emitter::emitOutputSLEB128(uint8_t* destination, int64_t value)
{
    uint8_t* buffer = destination + writeableOffset;
    bool     cont   = true;
    int      pos    = 0;
    while (cont)
    {
        uint8_t b = ((uint8_t)value & 0x7F);
        value >>= 7;
        bool isSignBitSet = (b & 0x40) != 0;
        if ((value == 0 && !isSignBitSet) || (value == -1 && isSignBitSet))
        {
            cont = false;
        }
        else
        {
            b |= 0x80;
        }
        buffer[pos++] = b;
    }
    return pos;
}

size_t emitter::emitRawBytes(uint8_t* destination, const void* source, size_t count)
{
    memcpy(destination + writeableOffset, source, count);
    return count;
}

size_t emitter::emitOutputOpcode(BYTE* dst, instruction ins)
{
    size_t   sz     = 0;
    unsigned opcode = GetInsOpcode(ins);
    uint8_t  prefix = GetOpcodePrefix(ins);

    if (prefix == 0)
    {
        noway_assert(FitsIn<uint8_t>(opcode));
        emitOutputByte(dst, opcode);
        sz += 1;
    }
    else
    {
        // Output prefix byte
        emitOutputByte(dst, prefix);
        sz += 1;
        // Output the rest of the opcode as a ULEB128
        sz += emitOutputULEB128(dst + sz, opcode);
    }
    return sz;
}

size_t emitter::emitOutputPaddedReloc(uint8_t* destination)
{
    static_assert(PADDED_RELOC_SIZE > 1);
    // Write zeroes with the bit set that indicates another byte is coming
    for (unsigned i = 0; i < PADDED_RELOC_SIZE - 1; i++)
    {
        destination += emitOutputByte(destination, 0x80);
    }

    emitOutputByte(destination, 0x0);
    return PADDED_RELOC_SIZE;
}

size_t emitter::emitOutputConstantFunclet(uint8_t* destination, const instrDesc* id, CorInfoReloc relocType)
{
    assert((emitGetInsSC(id) >= 0) && FitsIn<int32_t>(emitGetInsSC(id)));
    // Keep a valid funclet index even when the EE only records relocations.
    emitOutputULEB128Padded(destination, static_cast<uint32_t>(emitGetInsSC(id)));
    emitRecordRelocationWithAddlDelta(destination, emitCodeBlock, relocType, (int32_t)emitGetInsSC(id));
    return PADDED_RELOC_SIZE;
}

size_t emitter::emitOutputConstant(uint8_t* destination, const instrDesc* id, bool isSigned, CorInfoReloc relocType)
{
    if (id->idIsCnsReloc())
    {
        emitRecordRelocation(destination, (void*)emitGetInsSC(id), relocType);
        return emitOutputPaddedReloc(destination);
    }

    if (isSigned)
    {
        return emitOutputSLEB128(destination, (int64_t)emitGetInsSC(id));
    }
    else
    {
        return emitOutputULEB128(destination, (uint64_t)emitGetInsSC(id));
    }
}

size_t emitter::emitOutputValtypeSig(uint8_t* destination, WasmValueType valtype)
{
    if (valtype == WasmValueType::Invalid)
    {
        return emitOutputByte(destination, 0x40 /* block type of void */);
    }
    else
    {
        return emitOutputByte(destination, GetWasmValueTypeCode(valtype));
    }
}

size_t emitter::emitOutputInstr(insGroup* ig, instrDesc* id, BYTE** dp)
{
    const bool SIGNED   = true;
    const bool UNSIGNED = false;

    BYTE*       dst    = *dp;
    size_t      sz     = emitSizeOfInsDsc(id);
    instruction ins    = id->idIns();
    insFormat   insFmt = id->idInsFmt();

    switch (insFmt)
    {
        case IF_NONE:
            break;

        case IF_DEFERRED_CALL:
        {
            // #DeferredWasmCallRelocationProtocol
            // Lowering omits the final frame-identity/PEP argument from the call IR. Codegen
            // includes it in the exact Wasm signature, and this fixed-width bundle supplies it.
            // The managed CorInfoImpl consumes relocation callbacks in emission order: first
            // the frame identity, then metadata-only WASM_DEFERRED_CALL with the signature,
            // immediately followed by WASM_FUNCTION_INDEX_LEB for the target at the same offset.
            // The metadata callback writes no bytes and produces no object relocation. Its
            // signature occupies one pending slot until the function-index callback consumes it,
            // so another deferred call must not interleave these callbacks.
            // See #DeferredWasmCallRewriting for direct-call selection and indirect expansion.
            // The identity occupies the pointer-sized PEP parameter; on wasm64 its padded SLEB
            // is sign-extended by i64.const, as for the method's own frame identity.
            dst += emitOutputOpcode(dst, TARGET_POINTER_SIZE == 8 ? INS_i64_const : INS_i32_const);
            emitRecordRelocation(dst, reinterpret_cast<void*>(emitGetInsSC(id)),
                                 CorInfoReloc::WASM_METHOD_FRAME_IDENTITY_SLEB);
            dst += emitOutputPaddedReloc(dst);
            dst += emitOutputOpcode(dst, ins);
            emitRecordRelocation(dst, reinterpret_cast<void*>(id->idAddr()->iiaWasmSignature),
                                 CorInfoReloc::WASM_DEFERRED_CALL);
            dst += emitOutputConstant(dst, id, UNSIGNED, CorInfoReloc::WASM_FUNCTION_INDEX_LEB);
            break;
        }
        case IF_OPCODE:
        {
            dst += emitOutputOpcode(dst, ins);
            break;
        }
        case IF_BLOCK:
        {
            dst += emitOutputOpcode(dst, ins);
            dst += emitOutputValtypeSig(dst, (WasmValueType)emitGetInsSC(id));
            break;
        }
        case IF_ULEB128:
        {
            assert(!id->idIsCnsReloc());
            dst += emitOutputOpcode(dst, ins);
            dst += emitOutputULEB128(dst, (uint64_t)emitGetInsSC(id));
            break;
        }
        case IF_SLEB128:
        {
            assert(!id->idIsCnsReloc());
            dst += emitOutputOpcode(dst, ins);
            dst += emitOutputSLEB128(dst, (int64_t)emitGetInsSC(id));
            break;
        }
        case IF_MEMADDR:
        {
            dst += emitOutputOpcode(dst, ins);
            CorInfoReloc reloc = m_compiler->IsNativeAot() ? CorInfoReloc::WASM_MEMORY_ADDR_SLEB
                                                           : CorInfoReloc::WASM_MEMORY_ADDR_REL_SLEB;
            dst += emitOutputConstant(dst, id, SIGNED, reloc);
            break;
        }
        case IF_FUNCLETIDX:
        {
            dst += emitOutputOpcode(dst, ins);
            dst += emitOutputConstantFunclet(dst, id, CorInfoReloc::WASM_FUNCTION_INDEX_LEB);
            break;
        }
        case IF_FUNCLETPTR:
        {
            dst += emitOutputOpcode(dst, ins);
            dst += emitOutputConstantFunclet(dst, id, CorInfoReloc::WASM_TABLE_INDEX_SLEB);
            break;
        }
        case IF_FRAMEIDENTITY:
        {
            assert(m_compiler->IsNativeAot() || id->idIsCnsReloc());
            dst += emitOutputOpcode(dst, ins);
            void* target = m_compiler->IsNativeAot() ? static_cast<void*>(emitCodeBlock)
                                                     : reinterpret_cast<void*>(emitGetInsSC(id));
            emitRecordRelocation(dst, target, CorInfoReloc::WASM_METHOD_FRAME_IDENTITY_SLEB);
            dst += emitOutputPaddedReloc(dst);
            break;
        }
        case IF_DATAOFFS:
        {
            // Resolve the JIT data-section offset to a host pointer and record a
            // memory-address reloc (same shape as IF_MEMADDR).
            dst += emitOutputOpcode(dst, ins);
            UNATIVE_OFFSET dataOffs = (UNATIVE_OFFSET)emitGetInsSC(id);
            BYTE*          target   = emitDataOffsetToPtr(dataOffs);
            CorInfoReloc   reloc    = m_compiler->IsNativeAot() ? CorInfoReloc::WASM_MEMORY_ADDR_SLEB
                                                                : CorInfoReloc::WASM_MEMORY_ADDR_REL_SLEB;
            emitRecordRelocation(dst, target, reloc);
            dst += emitOutputPaddedReloc(dst);
            break;
        }
        case IF_FUNCPTR:
        {
            dst += emitOutputOpcode(dst, ins);
            dst += emitOutputConstant(dst, id, SIGNED, CorInfoReloc::WASM_TABLE_INDEX_SLEB);
            break;
        }
        case IF_FUNCIDX:
        {
            dst += emitOutputOpcode(dst, ins);
            dst += emitOutputConstant(dst, id, UNSIGNED, CorInfoReloc::WASM_FUNCTION_INDEX_LEB);
            break;
        }
        case IF_GLOBALIDX:
        {
            dst += emitOutputOpcode(dst, ins);
            dst += emitOutputConstant(dst, id, UNSIGNED, CorInfoReloc::WASM_GLOBAL_INDEX_LEB);
            break;
        }
        case IF_CALL_INDIRECT:
        {
            dst += emitOutputOpcode(dst, ins);
            dst += emitOutputConstant(dst, id, UNSIGNED, CorInfoReloc::WASM_TYPE_INDEX_LEB);
            dst += emitOutputULEB128(dst, 0);
            break;
        }
        case IF_F32:
        {
            dst += emitOutputOpcode(dst, ins);
            // Reinterpret the bits as a double constant and then truncate it to f32,
            //  then finally copy the raw truncated f32 bits to the output.
            cnsval_ssize_t bits = emitGetInsSC(id);
            double         value;
            float          truncated;
            memcpy(&value, &bits, sizeof(double));
            truncated = FloatingPointUtils::convertToSingle(value);
            dst += emitRawBytes(dst, &truncated, sizeof(float));
            break;
        }
        case IF_F64:
        {
            dst += emitOutputOpcode(dst, ins);
            // The int64 bits are actually a double constant we can copy directly
            //  to the output stream.
            cnsval_ssize_t bits = emitGetInsSC(id);
            dst += emitRawBytes(dst, &bits, sizeof(cnsval_ssize_t));
            break;
        }
        case IF_RAW_ULEB128:
        {
            cnsval_ssize_t constant = emitGetInsSC(id);
            dst += emitOutputULEB128(dst, (uint64_t)constant);
            break;
        }
        case IF_MEMARG:
        {
            dst += emitOutputOpcode(dst, ins);
            uint64_t align = emitGetAlignHintLog2(id);
            assert(align <= UINT32_MAX); // spec says memarg alignment is u32
            assert(align < 64);          // spec says align > 2^6 produces a memidx for multiple memories.
            dst += emitOutputULEB128(dst, align);
            CorInfoReloc reloc =
                m_compiler->IsNativeAot() ? CorInfoReloc::WASM_MEMORY_ADDR_LEB : CorInfoReloc::WASM_MEMORY_ADDR_REL_LEB;
            dst += emitOutputConstant(dst, id, UNSIGNED, reloc);
            break;
        }
        case IF_LOCAL_DECL:
        {
            assert(id->idIsLclVarDecl());
            cnsval_ssize_t count   = emitGetLclVarDeclCount(id);
            uint8_t        valType = GetWasmValueTypeCode(emitGetLclVarDeclType(id));
            dst += emitOutputULEB128(dst, (uint64_t)count);
            dst += emitOutputByte(dst, valType);
            break;
        }
        case IF_MEMIDX_MEMIDX:
        {
            dst += emitOutputOpcode(dst, ins);
            cnsval_ssize_t constant = emitGetInsSC(id);
            dst += emitOutputULEB128(dst, (uint64_t)constant);
            dst += emitOutputULEB128(dst, (uint64_t)constant);
            break;
        }
        case IF_TRY_TABLE:
        {
            dst += emitOutputOpcode(dst, ins);
            assert(id->idIsValTypeImm());

            // Add void as a WasmValueType?
            //
            WasmValueType valType = emitGetValTypeImmType(id);
            uint8_t       sig     = GetWasmValueTypeCode(valType);
            if (valType == WasmValueType::Invalid)
            {
                sig = 0x40;
            }
            cnsval_ssize_t caseCnt = emitGetValTypeImmImm(id);

            dst += emitOutputByte(dst, sig);
            dst += emitOutputULEB128(dst, (uint64_t)caseCnt);
            break;
        }
        case IF_CATCH_DECL:
        {
            // Kind 1: catch_ref with type tag. The tag is the well-known
            // CoreCLR RtlRestoreContext exception tag exported by the runtime;
            // crossgen2's WasmObjectWriter resolves this reloc to the tag index
            // of the module's imported `rtlRestoreContextTag`.
            uint8_t catchKind = 1;
            dst += emitOutputByte(dst, catchKind);

            emitRecordRelocation(dst, emitCodeBlock, CorInfoReloc::WASM_CLR_RESTORE_CONTEXT_EXCEPTION_TAG_LEB);
            dst += emitOutputPaddedReloc(dst);

            dst += emitOutputULEB128(dst, (int64_t)emitGetInsSC(id));
            break;
        }
        case IF_CODE_SIZE:
        {
            // We always emit this as 5 bytes
            FuncInfoDsc* const func        = m_compiler->funGetFunc(emitCurIG->igFuncIdx);
            UNATIVE_OFFSET     startOffset = func->startLoc->CodeOffset(this);
            UNATIVE_OFFSET     endOffset   = func->endLoc->CodeOffset(this);
            assert(endOffset >= (startOffset + PADDED_RELOC_SIZE));
            unsigned const size = endOffset - startOffset - PADDED_RELOC_SIZE;
            dst += emitOutputULEB128Padded(dst, (int64_t)size);
            break;
        }
        case IF_V128:
        {
            dst += emitOutputOpcode(dst, ins);
            const uint8_t* v128Value = emitGetV128ImmValue(id);
            dst += emitRawBytes(dst, v128Value, 16);
            break;
        }
        case IF_LANE:
        {
            dst += emitOutputOpcode(dst, ins);
            uint8_t laneIdx = emitGetLaneImmValue(id);
            dst += emitOutputByte(dst, laneIdx);
            break;
        }
        case IF_MEMARG_LANE:
        {
            dst += emitOutputOpcode(dst, ins);
            uint8_t  laneIdx = emitGetLaneImmValue(id);
            uint64_t align   = emitGetAlignHintLog2(id);
            uint64_t offset  = emitGetInsSC(id);
            assert(align < 64);
            dst += emitOutputULEB128(dst, align);
            dst += emitOutputULEB128(dst, offset);
            dst += emitOutputByte(dst, laneIdx);
            break;
        }
        default:
            unreached();
    }

#ifdef DEBUG
    bool dspOffs = m_compiler->opts.dspGCtbls;
    if (m_compiler->opts.disAsm || m_compiler->verbose)
    {
        emitDispIns(id, false, dspOffs, true, emitCurCodeOffs(*dp), *dp, (dst - *dp), ig);
    }
#else
    if (m_compiler->opts.disAsm)
    {
        emitDispIns(id, false, 0, true, emitCurCodeOffs(*dp), *dp, (dst - *dp), ig);
    }
#endif

    // Branch hints attach to `br_if` and `if` and say whether the condition is likely to be true.
    if ((id->idIns() == INS_br_if) || (id->idIns() == INS_if))
    {
        WasmBranchHint const branchHint = id->idWasmBranchHint();
        if (branchHint != WasmBranchHint::None)
        {
            FuncInfoDsc* const func                = m_compiler->funGetFunc(ig->igFuncIdx);
            unsigned const     functionStartOffset = func->startLoc->CodeOffset(this);
            unsigned const     instructionOffset   = emitCurCodeOffs(*dp);
            assert(instructionOffset >= functionStartOffset + PADDED_RELOC_SIZE);

            uint32_t const codeOffset = instructionOffset - functionStartOffset - PADDED_RELOC_SIZE;
            m_compiler->recordWasmBranchHint(ig->igFuncIdx, codeOffset, branchHint == WasmBranchHint::LikelyTrue);
        }
    }

    *dp = dst;
    return sz;
}

/*static*/ instruction emitter::emitJumpKindToIns(emitJumpKind jumpKind)
{
    const instruction emitJumpKindInstructions[] = {
        INS_nop,
#define JMP_SMALL(en, rev, ins) INS_##ins,
#include "emitjmps.h"
    };

    assert((unsigned)jumpKind < ArrLen(emitJumpKindInstructions));
    return emitJumpKindInstructions[jumpKind];
}

//--------------------------------------------------------------------
// emitDispIns: Dump the given instruction to jitstdout.
//
// Arguments:
//   id     - The instruction
//   isNew  - Whether the instruction is newly generated (before encoding).
//   doffs  - If true, always display the passed-in offset.
//   asmfm  - Whether the instruction should be displayed in assembly format.
//            If false some additional information may be printed for the instruction.
//   offset - The offset of the instruction. Only displayed if doffs is true or if !isNew && !asmfm.
//   code   - Pointer to the actual code, used for displaying the address and encoded bytes if turned on.
//   sz     - The size of the instruction, used to display the encoded bytes.
//   ig     - The instruction group containing the instruction.
//
void emitter::emitDispIns(
    instrDesc* id, bool isNew, bool doffs, bool asmfm, unsigned offset, BYTE* pCode, size_t sz, insGroup* ig)
{
#ifdef DEBUG
    if (EMITVERBOSE)
    {
        unsigned idNum = id->idDebugOnlyInfo()->idNum;
        printf("IN%04x: ", idNum);
    }
#endif

    if (pCode == nullptr)
    {
        sz = 0;
    }

    if (!isNew && !asmfm && sz)
    {
        doffs = true;
    }

    // Display the instruction address.
    emitDispInsAddr(pCode);

    // Display the instruction offset.
    emitDispInsOffs(offset, doffs);

    BYTE* pCodeRW = nullptr;
    if (pCode != nullptr)
    {
        /* Display the instruction hex code */
        assert(((pCode >= emitCodeBlock) && (pCode < emitCodeBlock + emitTotalHotCodeSize)) ||
               ((pCode >= emitColdCodeBlock) && (pCode < emitColdCodeBlock + emitTotalColdCodeSize)));

        pCodeRW = pCode + writeableOffset;
    }

    emitDispInsHex(id, pCodeRW, sz);

    printf("      ");

    instruction ins = id->idIns();
    insFormat   fmt = id->idInsFmt();

    emitDispInst(ins);

    auto dispJumpTargetIfAny = [this, id]() {
        if (m_debugInfoSize > 0)
        {
            BasicBlock* const targetBlock = id->idDebugOnlyInfo()->idTargetBlock;
            if (targetBlock != nullptr)
            {
                printf("      ;; ");
                insGroup* const targetGroup = (insGroup*)emitCodeGetCookie(targetBlock);
                assert(targetGroup != nullptr);
                emitPrintLabel(targetGroup);
            }
        }
    };

    auto dispHandleIfAny = [this, id]() {
        if (m_debugInfoSize > 0)
        {
            emitDispCommentForHandle(id->idDebugOnlyInfo()->idMemCookie, 0, id->idDebugOnlyInfo()->idFlags);
        }
    };

    auto dispLclVarInfoIfAny = [this, id]() {
        if (m_debugInfoSize > 0)
        {
            unsigned const lclNum = id->idDebugOnlyInfo()->idLclNum;
            if (lclNum != BAD_VAR_NUM)
            {
                printf("      ;; V%02u", lclNum);
                if (id->idDebugOnlyInfo()->idLclOffset != 0)
                {
                    printf("+%u", id->idDebugOnlyInfo()->idLclOffset);
                }
            }
        }
    };

    // The reference for the following style of display is wasm-objdump output.
    //
    switch (fmt)
    {
        case IF_NONE:
            printf(" (elided)");
            break;

        case IF_OPCODE:
            break;

        case IF_BLOCK:
        {
            WasmValueType valType = (WasmValueType)emitGetInsSC(id);
            if (valType != WasmValueType::Invalid)
            {
                printf(" %s", WasmValueTypeName(valType));
            }
            break;
        }

        case IF_RAW_ULEB128:
        case IF_ULEB128:
        case IF_FUNCIDX:
        case IF_DEFERRED_CALL:
        case IF_GLOBALIDX:
        {
            cnsval_ssize_t imm = emitGetInsSC(id);
            printf(" %" PRIu64, (uint64_t)imm);
            dispJumpTargetIfAny();
            dispHandleIfAny();
            dispLclVarInfoIfAny();
        }
        break;

        case IF_CALL_INDIRECT:
        {
            cnsval_ssize_t imm = emitGetInsSC(id);
            printf(" %" PRIu64 " 0", (uint64_t)imm);
            dispHandleIfAny();
        }
        break;
        case IF_MEMIDX_MEMIDX:
        {
            cnsval_ssize_t imm = emitGetInsSC(id);
            printf(" %" PRIu64 " %" PRIu64, (uint64_t)imm, (uint64_t)imm);
        }
        break;
        case IF_LOCAL_DECL:
        {
            unsigned int  count   = emitGetLclVarDeclCount(id);
            WasmValueType valType = emitGetLclVarDeclType(id);
            assert(count > 0); // we should not be declaring a local entry with zero count

            if (m_debugInfoSize > 0)
            {
                // With debug info: print the local offsets being declared
                int offs = id->idDebugOnlyInfo()->lclBaseIndex;
                if (count > 1)
                {
                    printf("[%u..%u] type=%s", offs, offs + count - 1, WasmValueTypeName(valType));
                }
                else // single local case
                {
                    printf("[%u] type=%s", offs, WasmValueTypeName(valType));
                }
            }
            else
            {
                // No debug info case: just print the count and type of the locals
                printf(" count=%u type=%s", count, WasmValueTypeName(valType));
            }
        }
        break;

        case IF_MEMADDR:
        case IF_FUNCPTR:
        case IF_SLEB128:
        {
            cnsval_ssize_t imm = emitGetInsSC(id);
            printf(" %" PRId64, (int64_t)imm);
            dispLclVarInfoIfAny();
        }
        break;

        case IF_FUNCLETPTR:
        case IF_FUNCLETIDX:
        case IF_FRAMEIDENTITY:
        {
            cnsval_ssize_t imm = emitGetInsSC(id);
            printf("funclet %lli", static_cast<long long>(imm));
            dispLclVarInfoIfAny();
        }
        break;

        case IF_DATAOFFS:
        {
            cnsval_ssize_t imm = emitGetInsSC(id);
            printf("data 0x%llx", static_cast<unsigned long long>(imm));
            dispLclVarInfoIfAny();
        }
        break;

        case IF_F32:
        case IF_F64:
        {
            cnsval_ssize_t bits = emitGetInsSC(id);
            double         value;
            memcpy(&value, &bits, sizeof(double));
            printf(" %f", value);
        }
        break;

        case IF_MEMARG:
        {
            unsigned       log2align = emitGetAlignHintLog2(id);
            cnsval_ssize_t offset    = emitGetInsSC(id);
            if (id->idIsCnsReloc())
            {
                printf(" %u reloc 0x%" PRIx64, log2align, (uint64_t)offset);
            }
            else
            {
                printf(" %u %" PRIu64, log2align, (uint64_t)offset);
            }
            dispLclVarInfoIfAny();
        }
        break;

        case IF_TRY_TABLE:
        {
            WasmValueType valType = emitGetValTypeImmType(id);

            if (valType != WasmValueType::Invalid)
            {
                printf(" %s", WasmValueTypeName(valType));
            }
        }
        break;

        case IF_CATCH_DECL:
        {
            // catch_ref RtlRestoreContextTag, depth
            printf(" RtlRestoreContextTag");
            dispJumpTargetIfAny();
        }
        break;

        case IF_CODE_SIZE:
        {
            // We should either have a non-null ig parameter, or emitCurIG should be set
            insGroup* curIG = ig;
            if (curIG == nullptr)
            {
                curIG = emitCurIG;
            }
            assert(curIG != nullptr);

            FuncInfoDsc* const func = m_compiler->funGetFunc(curIG->igFuncIdx);
            assert(func != nullptr);

            emitLocation* const startLoc = func->startLoc;
            emitLocation* const endLoc   = func->endLoc;

            if (startLoc != nullptr)
            {
                assert(endLoc != nullptr);
                UNATIVE_OFFSET codeSize = endLoc->CodeOffset(this) - startLoc->CodeOffset(this) - PADDED_RELOC_SIZE;
                printf(" %u", codeSize);
            }
            else
            {
                printf(" <not yet determined>");
            }
        }
        break;

        case IF_V128:
        {
            const uint8_t* imm = emitGetV128ImmValue(id);
            for (int i = 0; i < 16; i++)
            {
                printf(" 0x%02x", imm[i]);
            }
        }
        break;

        case IF_LANE:
        {
            uint8_t lane = emitGetLaneImmValue(id);
            printf(" [%u]", (uint8_t)lane);
        }
        break;

        case IF_MEMARG_LANE:
        {
            unsigned       log2align = emitGetAlignHintLog2(id);
            cnsval_ssize_t offset    = emitGetInsSC(id);
            printf(" %u %llu", log2align, static_cast<unsigned long long>(offset));
            dispLclVarInfoIfAny();

            uint8_t lane = emitGetLaneImmValue(id);
            printf(" [%u]", (uint8_t)lane);
        }
        break;

        default:
            unreached();
    }

    printf("\n");
}

//--------------------------------------------------------------------
// emitDispInst: Display the instruction name.
//
void emitter::emitDispInst(instruction ins)
{
    const char* instName = codeGen->genInsName(ins);
    printf("%s", instName);
}

//--------------------------------------------------------------------
// emitDispInsHex: Display (optionally) the instruction encoding in hex.
//
void emitter::emitDispInsHex(instrDesc* id, BYTE* code, size_t sz)
{
    if (!m_compiler->opts.disCodeBytes)
    {
        return;
    }

    // We do not display the instruction hex if we want diff-able disassembly
    if (!m_compiler->opts.disDiffable && (sz != 0))
    {
        static const int PAD_WIDTH = 28; // From wasm-objdump output.

        int length = 0;
        for (size_t i = 0; i < sz; i++)
        {
            length += printf(" %02X", code[i]);
        }
        if (length < PAD_WIDTH)
        {
            printf("%*c", PAD_WIDTH - length, ' ');
        }
        printf(" | ");
    }
}

#if defined(DEBUG) || defined(LATE_DISASM)
emitter::insExecutionCharacteristics emitter::getInsExecutionCharacteristics(instrDesc* id)
{
    // TODO-WASM: for real...
    insExecutionCharacteristics result;
    result.insThroughput = PERFSCORE_THROUGHPUT_1C;
    result.insLatency    = PERFSCORE_LATENCY_1C;
    return result;
}
#endif // defined(DEBUG) || defined(LATE_DISASM)

#ifdef DEBUG
void emitter::emitInsSanityCheck(instrDesc* id)
{
}
#endif // DEBUG

//----------------------------------------------------------------------------------------
// emitUpdateFuncletLocations: update the start and end locations of each funclet
//
void emitter::emitUpdateFuncletLocations()
{
    insGroup* ig   = emitIGlist;
    insGroup* prev = nullptr;

    while (ig != nullptr)
    {
        FuncInfoDsc* const func = m_compiler->funGetFunc(ig->igFuncIdx);

        if ((prev == nullptr) || (prev->igFuncIdx != ig->igFuncIdx))
        {
            func->startLoc = new (m_compiler, CMK_UnwindInfo) emitLocation(ig);
        }

        insGroup* const next = ig->igNext;

        if ((next == nullptr) || (next->igFuncIdx != ig->igFuncIdx))
        {
            func->endLoc = new (m_compiler, CMK_UnwindInfo) emitLocation(ig, ig->igInsCnt);
        }

        prev = ig;
        ig   = next;
    }
}
