// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

/*XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX
XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX
XX                                                                           XX
XX                               DecomposeLongs                              XX
XX                                                                           XX
XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX
XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX
*/

#ifndef _DECOMPOSELONGS_H_
#define _DECOMPOSELONGS_H_

#include "compiler.h"
#include "lower.h"

class DecomposeLongs
{
public:
    DecomposeLongs(Compiler* compiler, Lowering* lowering)
        : m_compiler(compiler)
        , m_lowering(lowering)
        , m_longLclLowHalves(compiler->getAllocator(CMK_Generic))
        , m_storeLclVarsTemps(compiler->getAllocator(CMK_Generic))
    {
    }

    void PrepareForDecomposition();
    void DecomposeBlock(BasicBlock* block);

    static void DecomposeRange(Compiler* compiler, Lowering* lowering, LIR::Range& range);

private:
    inline LIR::Range& Range() const
    {
        return *m_range;
    }

    void TrySplitLongLocal(unsigned lclNum);
    bool TryGetLongHalves(unsigned longLclNum, unsigned* loLclNum, unsigned* hiLclNum) const
    {
        if ((longLclNum >= m_longLclLowHalves.size()) || (m_longLclLowHalves[longLclNum] == BAD_VAR_NUM))
        {
            return false;
        }

        *loLclNum = m_longLclLowHalves[longLclNum];
        *hiLclNum = *loLclNum + 1;
        return true;
    }

    // Driver functions
    void     DecomposeRangeHelper();
    GenTree* DecomposeNode(GenTree* tree);

    // Per-node type decompose cases
    GenTree* DecomposeLclVar(LIR::Use& use);
    GenTree* DecomposeLclFld(LIR::Use& use);
    GenTree* DecomposeStoreLclVar(LIR::Use& use);
    GenTree* DecomposeStoreLclFld(LIR::Use& use);
    GenTree* DecomposeStoreLclVars(GenTreeStoreLclVars* store);
    GenTree* DecomposeCast(LIR::Use& use);
    GenTree* DecomposeCnsLng(LIR::Use& use);
    GenTree* DecomposeFieldList(GenTreeFieldList* fieldList, GenTreeOp* longNode);
    GenTree* DecomposeCall(LIR::Use& use);
    GenTree* DecomposeInd(LIR::Use& use);
    GenTree* DecomposeStoreInd(LIR::Use& use);
    GenTree* DecomposeNot(LIR::Use& use);
    GenTree* DecomposeNeg(LIR::Use& use);
    GenTree* DecomposeArith(LIR::Use& use);
    GenTree* DecomposeShift(LIR::Use& use);
    GenTree* DecomposeRotate(LIR::Use& use);
    GenTree* DecomposeMulLong(LIR::Use& use);
    GenTree* DecomposeUMod(LIR::Use& use);
    GenTree* DecomposeSelect(LIR::Use& use);

#ifdef FEATURE_HW_INTRINSICS
    GenTree* DecomposeHWIntrinsic(LIR::Use& use);
    GenTree* DecomposeHWIntrinsicGetElement(LIR::Use& use, GenTreeHWIntrinsic* node);
    GenTree* DecomposeHWIntrinsicToScalar(LIR::Use& use, GenTreeHWIntrinsic* node);
    GenTree* DecomposeHWIntrinsicMoveMask(LIR::Use& use, GenTreeHWIntrinsic* node);
#endif // FEATURE_HW_INTRINSICS

    GenTree* OptimizeCastFromDecomposedLong(GenTreeCast* cast, GenTree* nextNode);

    // Helper functions
    GenTree* FinalizeDecomposition(LIR::Use& use, GenTree* loResult, GenTree* hiResult, GenTree* insertResultAfter);
    GenTree* RepresentOpAsLocalVar(GenTree* op, GenTree* user, GenTree** edge);
    GenTree* EnsureIntSized(GenTree* node, bool signExtend);

    GenTree*          StoreNodeToVar(LIR::Use& use);
    void              DecomposeMultiRegStore(GenTreeLclVar* store);
    unsigned          GetStoreLclVarsTemp(unsigned index);
    static genTreeOps GetHiOper(genTreeOps oper);
    static genTreeOps GetLoOper(genTreeOps oper);

    // Data
    Compiler*   m_compiler;
    Lowering*   m_lowering;
    LIR::Range* m_range;

    jitstd::vector<unsigned> m_longLclLowHalves;
    jitstd::vector<unsigned> m_storeLclVarsTemps;
};

#endif // _DECOMPOSELONGS_H_
