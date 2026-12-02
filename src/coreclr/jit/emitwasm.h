// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

/************************************************************************/
/*             Debug-only routines to display instructions              */
/************************************************************************/

#if defined(DEBUG) || defined(LATE_DISASM)
void getInsSveExecutionCharacteristics(instrDesc* id, insExecutionCharacteristics& result);
#endif // defined(DEBUG) || defined(LATE_DISASM)

void emitDispInst(instruction ins);

/************************************************************************/
/*           The public entry points to output instructions             */
/************************************************************************/

public:
bool isValidVectorIndex(uint8_t elemsize, uint8_t index);
void emitIns(instruction ins);
void emitIns_BlockTy(instruction    ins,
                     WasmValueType  valType    = WasmValueType::Invalid,
                     WasmBranchHint branchHint = WasmBranchHint::None);
void emitIns_I(
    instruction ins, emitAttr attr, cnsval_ssize_t imm, bool isLastUse = false, unsigned lclNum = BAD_VAR_NUM);
void emitIns_Ty_I(instruction ins, WasmValueType ty, unsigned int imm);
void emitIns_I_Ty(instruction ins, unsigned int imm, WasmValueType valType, int offs);
void emitIns_J(instruction    ins,
               emitAttr       attr,
               cnsval_ssize_t imm,
               BasicBlock*    tgtBlock,
               WasmBranchHint branchHint = WasmBranchHint::None);
void emitIns_S(instruction ins, emitAttr attr, int varx, int offs);
void emitIns_R(instruction ins, emitAttr attr, regNumber reg);

void emitIns_R_I(instruction ins, emitAttr attr, regNumber reg, cnsval_ssize_t imm);
void emitIns_Mov(instruction ins, emitAttr attr, regNumber dstReg, regNumber srcReg, bool canSkip);
void emitIns_R_R(instruction ins, emitAttr attr, regNumber reg1, regNumber reg2);

void emitIns_S_R(instruction ins, emitAttr attr, regNumber ireg, int varx, int offs);

// Packed SIMD instruction emit functions
void emitIns_V128Imm(instruction ins, const uint8_t bytes[16]);
void emitIns_Lane(instruction ins, uint8_t laneIdx);
void emitIns_MemargLane(instruction ins, emitAttr attr, cnsval_ssize_t offset, uint8_t laneIdx);

void emitImageBase();
void emitAddressConstant(void* address);
void emitFuncletAddressConstant(cnsval_ssize_t funcletId);
void emitDataOffsetConstant(UNATIVE_OFFSET dataOffs);
void emitIns_MemargAddress(instruction ins, emitAttr attr, void* address);

static unsigned SizeOfULEB128(uint64_t value);
static unsigned SizeOfSLEB128(int64_t value);
static uint8_t  GetWasmValueTypeCode(WasmValueType type);
static unsigned emitGetAlignHintLog2(const instrDesc* id);

instrDesc*           emitNewInstrLclVarDecl(emitAttr attr, unsigned int localCount, WasmValueType type, int lclOffset);
static WasmValueType emitGetLclVarDeclType(const instrDesc* id);
static unsigned int  emitGetLclVarDeclCount(const instrDesc* id);

instrDesc*           emitNewInstrValTypeImm(emitAttr attr, WasmValueType type, unsigned int localCount);
static WasmValueType emitGetValTypeImmType(const instrDesc* id);
static unsigned int  emitGetValTypeImmImm(const instrDesc* id);

const uint8_t* emitGetV128ImmValue(const instrDesc* id);
uint8_t        emitGetLaneImmValue(const instrDesc* id);

/************************************************************************/
/*  Private members that deal with target-dependent instr. descriptors  */
/************************************************************************/

/************************************************************************/
/*               Private helpers for instruction output                 */
/************************************************************************/

private:
bool emitInsIsStore(instruction ins);

insFormat emitInsFormat(instruction ins);

size_t emitOutputULEB128(uint8_t* destination, uint64_t value);
size_t emitOutputULEB128Padded(uint8_t* destination, uint64_t value);
size_t emitOutputSLEB128(uint8_t* destination, int64_t value);
size_t emitRawBytes(uint8_t* destination, const void* source, size_t count);
size_t emitOutputOpcode(BYTE* dst, instruction ins);
size_t emitOutputPaddedReloc(uint8_t* destination);
size_t emitOutputConstant(uint8_t* destination, const instrDesc* id, bool isSigned, CorInfoReloc relocType);
size_t emitOutputConstantFunclet(uint8_t* destination, const instrDesc* id, CorInfoReloc relocType);

size_t emitOutputValtypeSig(uint8_t* destination, WasmValueType valtype);

void emitUpdateFuncletLocations();
