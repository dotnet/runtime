// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "jitpch.h"
#include "sideeffects.h"

#ifdef _MSC_VER
#pragma hdrstop
#endif

// RewriteNodeAsCall : Replace the given tree node by a GT_CALL.
//
// Arguments:
//    use                - A pointer-to-a-pointer for the tree node
//    sig                - The signature info for callHnd
//    parents            - A pointer to tree walk data providing the context
//    callHnd            - The method handle of the call to be generated
//    entryPoint         - The method entrypoint of the call to be generated
//    operands           - The operand  list of the call to be generated
//    operandCount       - The number of operands in the operand list
//    isSpecialIntrinsic - true if the GT_CALL should be marked as a special intrinsic
//
// Return Value:
//    None.
//
void Rationalizer::RewriteNodeAsCall(GenTree**             use,
                                     CORINFO_SIG_INFO*     sig,
                                     ArrayStack<GenTree*>& parents,
                                     CORINFO_METHOD_HANDLE callHnd,
#if defined(FEATURE_READYTORUN)
                                     CORINFO_CONST_LOOKUP entryPoint,
#endif // FEATURE_READYTORUN
                                     GenTree** operands,
                                     size_t    operandCount,
                                     bool      isSpecialIntrinsic)
{
    GenTree* const tree           = *use;
    GenTree* const treeFirstNode  = m_compiler->fgGetFirstNode(tree);
    GenTree* const insertionPoint = treeFirstNode->gtPrev;

    BlockRange().Remove(treeFirstNode, tree);

    // Create the call node
    GenTreeCall* call = m_compiler->gtNewCallNode(CT_USER_FUNC, callHnd, tree->TypeGet());

    if (isSpecialIntrinsic)
    {
#if defined(TARGET_XARCH)
        // Mark this as having been a special intrinsic node
        //
        // This is used on xarch to track that it may need vzeroupper inserted to
        // avoid the perf penalty on some hardware.

        call->gtCallMoreFlags |= GTF_CALL_M_SPECIAL_INTRINSIC;
#endif // TARGET_XARCH
    }

    assert(sig != nullptr);
    var_types retType = JITtype2varType(sig->retType);

    if (varTypeIsStruct(retType))
    {
        call->gtRetClsHnd = sig->retTypeClass;
        retType           = m_compiler->impNormStructType(sig->retTypeClass);

        if (retType != call->gtType)
        {
            assert(varTypeIsSIMD(retType));
            call->ChangeType(retType);
        }

#if FEATURE_MULTIREG_RET
        call->InitializeStructReturnType(m_compiler, sig->retTypeClass, call->GetUnmanagedCallConv());
#endif // FEATURE_MULTIREG_RET

        Compiler::structPassingKind howToReturnStruct;
        var_types                   returnType =
            m_compiler->getReturnTypeForStruct(sig->retTypeClass, call->GetUnmanagedCallConv(), &howToReturnStruct);

        if (howToReturnStruct == Compiler::SPK_ByReference)
        {
            assert(returnType == TYP_UNKNOWN);
            call->gtCallMoreFlags |= GTF_CALL_M_RETBUFFARG;
        }
    }

    CORINFO_ARG_LIST_HANDLE sigArg   = sig->args;
    size_t                  firstArg = 0;

    if (sig->hasThis())
    {
        GenTree*   operand = operands[0];
        NewCallArg arg     = NewCallArg::Primitive(operand).WellKnown(WellKnownArg::ThisPointer);

        call->gtArgs.PushBack(m_compiler, arg);
        call->gtFlags |= operand->gtFlags & GTF_ALL_EFFECT;

        firstArg++;
    }

    for (size_t i = firstArg; i < operandCount; i++)
    {
        GenTree* operand = operands[i];

        CORINFO_CLASS_HANDLE clsHnd = NO_CLASS_HANDLE;
        CorInfoType          corTyp = strip(m_compiler->info.compCompHnd->getArgType(sig, sigArg, &clsHnd));
        var_types            sigTyp = JITtype2varType(corTyp);

        NewCallArg arg;

        if (varTypeIsStruct(sigTyp))
        {
            // GenTreeFieldList should not have been introduced
            // for intrinsics that get rewritten back to user calls
            assert(!operand->OperIsFieldList());

            sigTyp = m_compiler->impNormStructType(clsHnd);

            if (varTypeIsMask(operand->TypeGet()))
            {
#if defined(FEATURE_MASKED_HW_INTRINSICS)
                // No managed call takes TYP_MASK, so convert it back to a TYP_SIMD

                unsigned  simdSize;
                var_types simdBaseType = m_compiler->getBaseTypeAndSizeOfSIMDType(clsHnd, &simdSize);
                assert(simdSize != 0);

                GenTree* cvtNode = m_compiler->gtNewSimdCvtMaskToVectorNode(sigTyp, operand, simdBaseType, simdSize);
                BlockRange().InsertAfter(operand, LIR::Range(m_compiler->fgSetTreeSeq(cvtNode), cvtNode));
                operand = cvtNode;
#else
                unreached();
#endif // FEATURE_HW_INTRINSICS
            }
            arg = NewCallArg::Struct(operand, sigTyp, m_compiler->typGetObjLayout(clsHnd));
        }
        else
        {
            arg = NewCallArg::Primitive(operand, sigTyp);
        }

        call->gtArgs.PushBack(m_compiler, arg);
        call->gtFlags |= operand->gtFlags & GTF_ALL_EFFECT;

        sigArg = m_compiler->info.compCompHnd->getArgNext(sigArg);
    }

#if defined(FEATURE_READYTORUN)
    call->AsCall()->setEntryPoint(entryPoint);
#endif // FEATURE_READYTORUN

    unsigned tmpNum = BAD_VAR_NUM;

    if (call->ShouldHaveRetBufArg())
    {
        assert(call->ShouldHaveRetBufArg());

        tmpNum = m_compiler->lvaGrabTemp(true DEBUGARG("return buffer for hwintrinsic"));
        m_compiler->lvaSetStruct(tmpNum, sig->retTypeClass, false);

        GenTree*   destAddr = m_compiler->gtNewLclVarAddrNode(tmpNum, TYP_I_IMPL);
        NewCallArg newArg   = NewCallArg::Primitive(destAddr).WellKnown(WellKnownArg::RetBuffer);

        call->gtArgs.InsertAfterThisOrFirst(m_compiler, newArg);
        call->gtType = TYP_VOID;
    }

    call = m_compiler->fgMorphArgs(call);

    GenTree* result = call;

    // Replace "tree" with "call"
    if (parents.Height() > 1)
    {
        if (tmpNum != BAD_VAR_NUM)
        {
            result = m_compiler->gtNewLclvNode(tmpNum, retType);
        }

        if (varTypeIsMask(tree->TypeGet()))
        {
#if defined(FEATURE_MASKED_HW_INTRINSICS)
            // No managed call returns TYP_MASK, so convert it from a TYP_SIMD

            unsigned  simdSize;
            var_types simdBaseType = m_compiler->getBaseTypeAndSizeOfSIMDType(call->gtRetClsHnd, &simdSize);
            assert(simdSize != 0);

            result = m_compiler->gtNewSimdCvtVectorToMaskNode(TYP_MASK, result, simdBaseType, simdSize);

            if (tmpNum == BAD_VAR_NUM)
            {
                // Propagate flags of "call" to its parent.
                result->gtFlags |= (call->gtFlags & GTF_ALL_EFFECT) | GTF_CALL;
            }
#else
            unreached();
#endif // FEATURE_HW_INTRINSICS
        }

        parents.Top(1)->ReplaceOperand(use, result);

        if (tmpNum != BAD_VAR_NUM)
        {
            // We have a return buffer, so we need to insert both the result and the call
            // since they are independent trees. If we have a convert node, it will indirectly
            // insert the local node.

            m_compiler->gtSetEvalOrder(result);
            BlockRange().InsertAfter(insertionPoint, LIR::Range(m_compiler->fgSetTreeSeq(result), result));

            m_compiler->gtSetEvalOrder(call);
            BlockRange().InsertAfter(insertionPoint, LIR::Range(m_compiler->fgSetTreeSeq(call), call));
        }
        else
        {
            // We don't have a return buffer, so we only need to insert the result, which
            // will indirectly insert the call in the case we have a convert node as well.

            m_compiler->gtSetEvalOrder(result);
            BlockRange().InsertAfter(insertionPoint, LIR::Range(m_compiler->fgSetTreeSeq(result), result));
        }
    }
    else
    {
        // If there's no parent, the tree being replaced is the root of the
        // statement (and no special handling is necessary).
        *use = result;

        m_compiler->gtSetEvalOrder(call);
        BlockRange().InsertAfter(insertionPoint, LIR::Range(m_compiler->fgSetTreeSeq(call), call));
    }

    if (tmpNum == BAD_VAR_NUM)
    {
        // Propagate flags of "call" to its parents.
        GenTreeFlags callFlags = (call->gtFlags & GTF_ALL_EFFECT) | GTF_CALL;

        // 0 is current node, so start at 1
        for (int i = 1; i < parents.Height(); i++)
        {
            parents.Top(i)->gtFlags |= callFlags;
        }
    }
    else
    {
        // Normally the call replaces the node in pre-order, so we automatically continue visiting the call.
        // However, when we have a retbuf the node is replaced by a local with the call inserted before it,
        // so we need to make sure we visit it here.
        RationalizeVisitor visitor(*this);
        GenTree*           node = call;
        visitor.WalkTree(&node, nullptr);
        assert(node == call);
    }

    // Since "tree" is replaced with "result", pop "tree" node (i.e the current node)
    // and replace it with "result" on parent stack.
    assert(parents.Top() == tree);
    (void)parents.Pop();
    parents.Push(result);
}

// RewriteIntrinsicAsUserCall : Rewrite an intrinsic operator as a GT_CALL to the original method.
//
// Arguments:
//    use     - A pointer-to-a-pointer for the intrinsic node
//    parents - A pointer to tree walk data providing the context
//
// Return Value:
//    None.
//
// Some intrinsics, such as operation Sqrt, are rewritten back to calls, and some are not.
// The ones that are not being rewritten here must be handled in Codegen.
// Conceptually, the lower is the right place to do the rewrite. Keeping it in rationalization is
// mainly for throughput issue.
void Rationalizer::RewriteIntrinsicAsUserCall(GenTree** use, ArrayStack<GenTree*>& parents)
{
    GenTreeIntrinsic* intrinsic = (*use)->AsIntrinsic();

    GenTree* operands[2];
    size_t   operandCount = 0;

    operands[0] = intrinsic->gtGetOp1();

    if (operands[0] != nullptr)
    {
        operandCount++;
    }

    operands[1] = intrinsic->gtGetOp2();

    if (operands[1] != nullptr)
    {
        operandCount++;
    }

    CORINFO_METHOD_HANDLE callHnd = intrinsic->gtMethodHandle;

    CORINFO_SIG_INFO sigInfo;
    m_compiler->eeGetMethodSig(callHnd, &sigInfo);

    // Regular Intrinsics often have their fallback in native and so
    // should be treated as "special" once they become calls.
    bool isSpecialIntrinsic = true;

    RewriteNodeAsCall(use, &sigInfo, parents, callHnd,
#if defined(FEATURE_READYTORUN)
                      intrinsic->gtEntryPoint,
#endif // FEATURE_READYTORUN
                      operands, operandCount, isSpecialIntrinsic);
}

//
// Pre-order rewriting for HW Intrinsics
//
#if defined(FEATURE_HW_INTRINSICS)
// RewriteHWIntrinsicAsUserCall : Rewrite a hwintrinsic node as a GT_CALL to the original method.
//
// Arguments:
//    use     - A pointer-to-a-pointer for the intrinsic node
//    parents - A pointer to tree walk data providing the context
//
// Return Value:
//    None.
void Rationalizer::RewriteHWIntrinsicAsUserCall(GenTree**             use,
                                                ArrayStack<GenTree*>& parents,
                                                RationalizeVisitor*   revisitor)
{
    GenTreeHWIntrinsic* hwintrinsic  = (*use)->AsHWIntrinsic();
    NamedIntrinsic      intrinsicId  = hwintrinsic->GetHWIntrinsicId();
    var_types           simdBaseType = hwintrinsic->GetSimdBaseType();
    uint32_t            simdSize     = hwintrinsic->GetSimdSize();
    var_types           retType      = hwintrinsic->TypeGet();

    GenTree** operands     = hwintrinsic->GetOperandArray();
    size_t    operandCount = hwintrinsic->GetOperandCount();

    CORINFO_METHOD_HANDLE callHnd = hwintrinsic->GetMethodHandle();

    CORINFO_SIG_INFO sigInfo;
    m_compiler->eeGetMethodSig(callHnd, &sigInfo);

    GenTree* result = nullptr;

    switch (intrinsicId)
    {
#if defined(TARGET_XARCH)
        case NI_AVX_Compare:
        case NI_AVX_CompareScalar:
        case NI_AVX512_CompareMask:
        {
            assert(operandCount == 3);

            GenTree* op1 = operands[0];
            GenTree* op2 = operands[1];
            GenTree* op3 = operands[2];

            if (!op3->IsCnsIntOrI())
            {
                break;
            }

            FloatComparisonMode mode = static_cast<FloatComparisonMode>(op3->AsIntConCommon()->IntegralValue());
            NamedIntrinsic      id =
                HWIntrinsicInfo::lookupIdForFloatComparisonMode(intrinsicId, mode, simdBaseType, simdSize);

            if (id == intrinsicId)
            {
                break;
            }

            result = m_compiler->gtNewSimdHWIntrinsicNode(retType, op1, op2, id, simdBaseType, simdSize);
            break;
        }
#endif // TARGET_XARCH

#if !defined(TARGET_WASMARCH)
        case NI_Vector_CreateGeometricSequence:
        {
            assert(operandCount == 2);

            GenTree* op1 = operands[0];
            GenTree* op2 = operands[1];

            // This builds a constant multiplier vector and, when op1 is not constant, multiplies it by a broadcast of
            // op1. The multiplier must be constant.
            if (op2->OperIsConst())
            {
#if defined(TARGET_ARM64)
                // If the base type is long, we need to bail on ARM64
                // because it does not have a general SIMD 64-bit integer multiply.
                // If op1 is constant, the result folds to a vector constant so we can proceed anyway.
                // If there is only one element, we can still proceed as no vector multiply is needed.
                bool canGenerate = !varTypeIsLong(simdBaseType) || op1->OperIsConst() || (simdSize == 8);
#elif defined(TARGET_XARCH)
                // AVX2 support is required for 256-bit integral vectors.
                // While floating-point vectors and non-256-bit sizes do not need AVX2.
                // Also, if op1 is constant, the result folds to a vector constant so we can proceed anyway.
                bool canGenerate = op1->OperIsConst() || (simdSize != 32) || !varTypeIsIntegral(simdBaseType) ||
                                   m_compiler->compOpportunisticallyDependsOn(InstructionSet_AVX2);
#else
#error Unsupported platform
#endif // !TARGET_XARCH && !TARGET_ARM64

                if (canGenerate)
                {
                    result =
                        m_compiler->gtNewSimdCreateGeometricSequenceNode(retType, op1, op2, simdBaseType, simdSize);
                }
            }
            break;
        }
#endif // !TARGET_WASMARCH

        case NI_Vector_Shuffle:
        case NI_Vector_ShuffleNative:
        case NI_Vector_ShuffleNativeFallback:
        {
            assert(operandCount == 2);
            assert(((*use)->gtFlags & GTF_REVERSE_OPS) == 0); // gtNewSimdShuffleNode with reverse ops is not supported

            GenTree* op1 = operands[0];
            GenTree* op2 = operands[1];

            bool isShuffleNative = intrinsicId != NI_Vector_Shuffle;

            // Check if the required intrinsics to emit are available.
            if (!m_compiler->IsValidForShuffle(op2, simdSize, simdBaseType, nullptr, isShuffleNative))
            {
                break;
            }

            result = m_compiler->gtNewSimdShuffleNode(retType, op1, op2, simdBaseType, simdSize, isShuffleNative);

            if (result == op1)
            {
                // The simd shuffle folded to op1. That means op2 should be a vector constant,
                // and we can simply remove the shuffle (hwintrinsic) and the constant (op2) from the block range, and
                // replace the shuffle with op1 with no node re-sequencing.
                assert(op2->IsCnsVec());
                JITDUMP("Removing outer identity shuffle:\n");
                DISPNODE(hwintrinsic);
                DISPNODE(op2);
                BlockRange().Remove(hwintrinsic);
                BlockRange().Remove(op2);

                GenTree* user;
                if (parents.Height() > 1)
                {
                    parents.Top(1)->ReplaceOperand(use, result);
                    user = parents.Top(1);
                }
                else
                {
                    // No parent
                    *use = result;
                    user = nullptr;
                }
                // Since "hwintrinsic" is replaced with "result", pop "hwintrinsic" node (i.e the current node)
                // and replace it with "result" on parent stack.
                assert(parents.Top() == hwintrinsic);
                (void)parents.Pop();
                parents.Push(result);

                // We need to revisit the new root node (op1) to make sure it is properly processed.
                // We don't expect the revisit to ever terminate the walk.
                Compiler::fgWalkResult visitResult = revisitor->PreOrderVisit(use, user);
                assert(visitResult == Compiler::fgWalkResult::WALK_CONTINUE);

                return;
            }

            break;
        }

#if defined(TARGET_XARCH)
        case NI_Vector_ExtractMostSignificantBits:
        {
            if (simdSize == 16)
            {
                // We want to keep this as is, because we'll rewrite it in post-order
                assert(varTypeIsShort(simdBaseType));
                return;
            }
            FALLTHROUGH;
        }
#endif // TARGET_XARCH

        default:
        {
            if (sigInfo.numArgs == 0)
            {
                break;
            }

            GenTree* immOp1 = nullptr;
            GenTree* immOp2 = nullptr;

            int  immLowerBound   = 0;
            int  immUpperBound   = 0;
            bool hasFullRangeImm = false;
            bool mustExpand      = false;
            bool useFallback     = false;

#if defined(TARGET_XARCH)
            immOp1 = operands[operandCount - 1];

            if (!HWIntrinsicInfo::isImmOp(intrinsicId, immOp1))
            {
                break;
            }

            immUpperBound   = HWIntrinsicInfo::lookupImmUpperBound(intrinsicId);
            hasFullRangeImm = HWIntrinsicInfo::HasFullRangeImm(intrinsicId);
#elif defined(TARGET_ARM64)
            if (!HWIntrinsicInfo::HasImmediateOperand(intrinsicId))
            {
                break;
            }

            // Position of the immediates from top of stack
            int imm1Pos = -1;
            int imm2Pos = -1;

            HWIntrinsicInfo::GetImmOpsPositions(intrinsicId, &sigInfo, &imm1Pos, &imm2Pos);

            if (imm1Pos >= 0)
            {
                immOp1 = operands[operandCount - (1 + imm1Pos)];
                assert(HWIntrinsicInfo::isImmOp(intrinsicId, immOp1));
            }

            if (imm2Pos >= 0)
            {
                immOp2 = operands[operandCount - (1 + imm2Pos)];
                assert(HWIntrinsicInfo::isImmOp(intrinsicId, immOp2));
            }

            unsigned  immSimdSize     = simdSize;
            var_types immSimdBaseType = simdBaseType;

            if (immOp2 != nullptr)
            {
                m_compiler->getHWIntrinsicImmTypes(intrinsicId, &sigInfo, 2, &immSimdSize, &immSimdBaseType);
                HWIntrinsicInfo::lookupImmBounds(intrinsicId, immSimdSize, immSimdBaseType, 2, &immLowerBound,
                                                 &immUpperBound);

                if (m_compiler->CheckHWIntrinsicImmRange(intrinsicId, simdBaseType, immOp2, mustExpand, immLowerBound,
                                                         immUpperBound, hasFullRangeImm, &useFallback))
                {
                    // Set this as nullptr so we stay an intrinsic if both immediates are constant and in range
                    immOp2 = nullptr;
                }

                immSimdSize     = simdSize;
                immSimdBaseType = simdBaseType;
            }

            m_compiler->getHWIntrinsicImmTypes(intrinsicId, &sigInfo, 1, &immSimdSize, &immSimdBaseType);
            HWIntrinsicInfo::lookupImmBounds(intrinsicId, immSimdSize, immSimdBaseType, 1, &immLowerBound,
                                             &immUpperBound);
#endif

            if ((immOp2 == nullptr) && (immOp1 != nullptr))
            {
                if (m_compiler->CheckHWIntrinsicImmRange(intrinsicId, simdBaseType, immOp1, mustExpand, immLowerBound,
                                                         immUpperBound, hasFullRangeImm, &useFallback))
                {
                    // We're already in the right shape, so just stop tracking ourselves as a user call
                    hwintrinsic->gtFlags &= ~(GTF_HW_USER_CALL | GTF_EXCEPT | GTF_CALL);
                    return;
                }
            }
            break;
        }
    }

    if (result != nullptr)
    {
        GenTree* const hwintrinsicFirstNode = m_compiler->fgGetFirstNode(hwintrinsic);
        GenTree* const insertionPoint       = hwintrinsicFirstNode->gtPrev;

        BlockRange().Remove(hwintrinsicFirstNode, hwintrinsic);

        // Replace "tree" with "call"
        if (parents.Height() > 1)
        {
            parents.Top(1)->ReplaceOperand(use, result);
        }
        else
        {
            // If there's no parent, the tree being replaced is the root of the
            // statement (and no special handling is necessary).
            *use = result;
        }

        m_compiler->gtSetEvalOrder(result);
        BlockRange().InsertAfter(insertionPoint, LIR::Range(m_compiler->fgSetTreeSeq(result), result));

        // Since "hwintrinsic" is replaced with "result", pop "hwintrinsic" node (i.e the current node)
        // and replace it with "result" on parent stack.
        assert(parents.Top() == hwintrinsic);
        (void)parents.Pop();
        parents.Push(result);

        return;
    }

    // Hardware Intrinsics have their fallback in managed and so
    // shouldn't be treated as "special" once they become calls.
    bool isSpecialIntrinsic = false;

    RewriteNodeAsCall(use, &sigInfo, parents, callHnd,
#if defined(FEATURE_READYTORUN)
                      hwintrinsic->GetEntryPoint(),
#endif // FEATURE_READYTORUN
                      operands, operandCount, isSpecialIntrinsic);
}
#endif // FEATURE_HW_INTRINSICS

//
// Post-order rewriting for HW Intrinsics
//
#if defined(FEATURE_HW_INTRINSICS)
// RewriteHWIntrinsic: Rewrite a hwintrinsic node
//
// Arguments:
//    use     - A pointer to the hwintrinsic node
//    parents - A reference to tree walk data providing the context
//
void Rationalizer::RewriteHWIntrinsic(GenTree** use, Compiler::GenTreeStack& parents)
{
    GenTreeHWIntrinsic* node = (*use)->AsHWIntrinsic();

    // Intrinsics should have already been rewritten back into user calls.
    assert(!node->IsUserCall());

    NamedIntrinsic intrinsic = node->GetHWIntrinsicId();

    switch (intrinsic)
    {
#if defined(TARGET_XARCH)
        case NI_AVX512_BlendVariableMask:
        {
            RewriteHWIntrinsicBlendv(use, parents);
            break;
        }

        case NI_AVX512_ConvertMaskToVector:
        case NI_AVX512_MoveMask:
        {
            RewriteHWIntrinsicMaskOp(use, parents);
            break;
        }
#endif // TARGET_XARCH

        case NI_Vector_ExtractMostSignificantBits:
        {
            RewriteHWIntrinsicExtractMsb(use, parents);
            break;
        }

        default:
        {
            break;
        }
    }
}

#if defined(TARGET_XARCH)
//----------------------------------------------------------------------------------------------
// RewriteHWIntrinsicBlendv: Rewrites a hwintrinsic blendv operation
//
// Arguments:
//    use     - A pointer to the hwintrinsic node
//    parents - A reference to tree walk data providing the context
//
void Rationalizer::RewriteHWIntrinsicBlendv(GenTree** use, Compiler::GenTreeStack& parents)
{
    GenTreeHWIntrinsic* node = (*use)->AsHWIntrinsic();

    // We normalize all comparisons to be of TYP_MASK on import. However, if we
    // get to rationalization and we cannot take advantage of embedded masking
    // then we want to rewrite things to just directly produce TYP_SIMD instead.

    NamedIntrinsic intrinsic    = node->GetHWIntrinsicId();
    var_types      retType      = node->TypeGet();
    var_types      simdBaseType = node->GetSimdBaseType();
    unsigned       simdSize     = node->GetSimdSize();

    if (simdSize == 64)
    {
        return;
    }

    GenTree*  op2 = node->Op(2);
    GenTree*& op3 = node->Op(3);

    // We're in the post-order visit and are traversing in execution order, so
    // everything between op2 and node will have already been rewritten to LIR
    // form and doing the IsInvariantInRange check is safe. This allows us to
    // catch cases where something is embedded masking compatible but where we
    // could never actually contain it and so we want to rewrite it to the non-mask
    // variant
    SideEffectSet scratchSideEffects;

    // If the mask was originally a vector, we don't want to create a mask solely for
    // the purpose of embedding it. vpmov*2m is relatively costly compared to blendvp*.
    if (op3->OperIsConvertVectorToMask())
    {
        // The non-mask blend instructions only come in byte (pblendvb) or floating
        // (blendvp[sd]) forms. We can use the byte variant as long as we have a
        // per-element mask, or we can simply use the equivalent-sized floating type.
        GenTree* maskVector = op3->AsHWIntrinsic()->Op(1);

        if (!maskVector->IsVectorPerElementMask(m_compiler, simdBaseType, simdSize))
        {
            switch (simdBaseType)
            {
                case TYP_SHORT:
                case TYP_USHORT:
                {
                    return;
                }

                case TYP_INT:
                case TYP_UINT:
                {
                    simdBaseType = TYP_FLOAT;
                    break;
                }

                case TYP_LONG:
                case TYP_ULONG:
                {
                    simdBaseType = TYP_DOUBLE;
                    break;
                }

                default:
                {
                    break;
                }
            }
        }
    }
    else if (scratchSideEffects.IsLirInvariantInRange(m_compiler, op2, node))
    {
        unsigned  tgtMaskSize     = simdSize / genTypeSize(simdBaseType);
        var_types tgtSimdBaseType = TYP_UNDEF;

        if (op2->isEmbeddedMaskingCompatible(m_compiler, simdSize, tgtMaskSize, tgtSimdBaseType))
        {
            // We are going to utilize the embedded mask, so we don't need to rewrite. However,
            // we want to fixup the simdBaseType here since it simplifies lowering and allows
            // both embedded broadcast and the mask to be live simultaneously.

            if (tgtSimdBaseType != TYP_UNDEF)
            {
                op2->AsHWIntrinsic()->SetSimdBaseType(tgtSimdBaseType);
            }
            return;
        }
    }

    if (!ShouldRewriteToNonMaskHWIntrinsic(op3))
    {
        return;
    }

    parents.Push(op3);
    RewriteHWIntrinsicToNonMask(&op3, parents);
    (void)parents.Pop();

    if (simdSize == 32)
    {
        if (varTypeIsIntegral(simdBaseType))
        {
            intrinsic = NI_AVX2_BlendVariable;
        }
        else
        {
            intrinsic = NI_AVX_BlendVariable;
        }
    }
    else
    {
        intrinsic = NI_X86Base_BlendVariable;
    }

    node->SetSimdBaseType(simdBaseType);
    node->ChangeHWIntrinsicId(intrinsic);
}

//----------------------------------------------------------------------------------------------
// RewriteHWIntrinsicMaskOp: Rewrites a hwintrinsic mask operation
//
// Arguments:
//    use     - A pointer to the hwintrinsic node
//    parents - A reference to tree walk data providing the context
//
void Rationalizer::RewriteHWIntrinsicMaskOp(GenTree** use, Compiler::GenTreeStack& parents)
{
    GenTreeHWIntrinsic* node = (*use)->AsHWIntrinsic();

    // We normalize all comparisons to be of TYP_MASK on import. However, if we
    // get to rationalization and we're just converting that back to TYP_SIMD,
    // then we want to rewrite things to just directly produce TYP_SIMD instead.

    NamedIntrinsic intrinsic    = node->GetHWIntrinsicId();
    var_types      retType      = node->TypeGet();
    var_types      simdBaseType = node->GetSimdBaseType();
    unsigned       simdSize     = node->GetSimdSize();

    if (simdSize == 64)
    {
        // we must always use the evex encoding
        return;
    }

    if ((intrinsic == NI_AVX512_MoveMask) && varTypeIsShort(simdBaseType))
    {
        // we need to keep the evex form as it's more efficient
        return;
    }

    GenTree*& op1 = node->Op(1);

    if (!ShouldRewriteToNonMaskHWIntrinsic(op1))
    {
        return;
    }

    parents.Push(op1);
    RewriteHWIntrinsicToNonMask(&op1, parents);
    (void)parents.Pop();

    if (intrinsic == NI_AVX512_ConvertMaskToVector)
    {
        if (parents.Height() > 1)
        {
            parents.Top(1)->ReplaceOperand(use, op1);
        }
        else
        {
            *use = op1;
        }
        BlockRange().Remove(node);

        // Adjust the parent stack
        assert(parents.Top() == node);
        (void)parents.Pop();
        parents.Push(op1);
    }
    else
    {
        assert(intrinsic == NI_AVX512_MoveMask);

        switch (simdBaseType)
        {
            case TYP_BYTE:
            case TYP_UBYTE:
            {
                intrinsic = (simdSize == 32) ? NI_AVX2_MoveMask : NI_X86Base_MoveMask;
                break;
            }

            case TYP_INT:
            case TYP_UINT:
            case TYP_FLOAT:
            {
                simdBaseType = TYP_FLOAT;
                intrinsic    = (simdSize == 32) ? NI_AVX_MoveMask : NI_X86Base_MoveMask;
                break;
            }

            case TYP_LONG:
            case TYP_ULONG:
            case TYP_DOUBLE:
            {
                simdBaseType = TYP_DOUBLE;
                intrinsic    = (simdSize == 32) ? NI_AVX_MoveMask : NI_X86Base_MoveMask;
                break;
            }

            default:
            {
                unreached();
            }
        }

        node->SetSimdBaseType(simdBaseType);
        node->ChangeHWIntrinsicId(intrinsic);
    }
}

//----------------------------------------------------------------------------------------------
// RewriteHWIntrinsicToNonMask: Rewrites a hwintrinsic to its non-mask form
//
//  Arguments:
//    use     - A pointer to the hwintrinsic node
//    parents - A reference to tree walk data providing the context
//
void Rationalizer::RewriteHWIntrinsicToNonMask(GenTree** use, Compiler::GenTreeStack& parents)
{
    GenTreeHWIntrinsic* node = (*use)->AsHWIntrinsic();

    assert(node->TypeIs(TYP_MASK));
    assert(ShouldRewriteToNonMaskHWIntrinsic(node));

    NamedIntrinsic intrinsic = node->GetHWIntrinsicId();

    switch (intrinsic)
    {
        case NI_AVX512_AndMask:
        {
            RewriteHWIntrinsicBitwiseOpToNonMask(use, parents, GT_AND);
            break;
        }

        case NI_AVX512_AndNotMask:
        {
            RewriteHWIntrinsicBitwiseOpToNonMask(use, parents, GT_AND_NOT);
            break;
        }

        case NI_AVX512_NotMask:
        {
            RewriteHWIntrinsicBitwiseOpToNonMask(use, parents, GT_NOT);
            break;
        }

        case NI_AVX512_OrMask:
        {
            RewriteHWIntrinsicBitwiseOpToNonMask(use, parents, GT_OR);
            break;
        }

        case NI_AVX512_XorMask:
        {
            RewriteHWIntrinsicBitwiseOpToNonMask(use, parents, GT_XOR);
            break;
        }

        case NI_AVX512_CompareMask:
        case NI_AVX512_CompareEqualMask:
        case NI_AVX512_CompareGreaterThanMask:
        case NI_AVX512_CompareGreaterThanOrEqualMask:
        case NI_AVX512_CompareLessThanMask:
        case NI_AVX512_CompareLessThanOrEqualMask:
        case NI_AVX512_CompareNotEqualMask:
        case NI_AVX512_CompareNotGreaterThanMask:
        case NI_AVX512_CompareNotGreaterThanOrEqualMask:
        case NI_AVX512_CompareNotLessThanMask:
        case NI_AVX512_CompareNotLessThanOrEqualMask:
        case NI_AVX512_CompareOrderedMask:
        case NI_AVX512_CompareUnorderedMask:
        {
            var_types simdBaseType = node->GetSimdBaseType();
            unsigned  simdSize     = node->GetSimdSize();
            var_types simdType     = Compiler::getSIMDTypeForSize(simdSize);

            switch (intrinsic)
            {
                case NI_AVX512_CompareMask:
                {
                    intrinsic = NI_AVX_Compare;
                    break;
                }

                case NI_AVX512_CompareEqualMask:
                {
                    if (simdSize == 32)
                    {
                        if (varTypeIsIntegral(simdBaseType))
                        {
                            intrinsic = NI_AVX2_CompareEqual;
                        }
                        else
                        {
                            intrinsic = NI_AVX_CompareEqual;
                        }
                    }
                    else
                    {
                        intrinsic = NI_X86Base_CompareEqual;
                    }
                    break;
                }

                case NI_AVX512_CompareGreaterThanMask:
                {
                    if (simdSize == 32)
                    {
                        if (varTypeIsIntegral(simdBaseType))
                        {
                            intrinsic = NI_AVX2_CompareGreaterThan;
                        }
                        else
                        {
                            intrinsic = NI_AVX_CompareGreaterThan;
                        }
                    }
                    else
                    {
                        intrinsic = NI_X86Base_CompareGreaterThan;
                    }
                    break;
                }

                case NI_AVX512_CompareGreaterThanOrEqualMask:
                {
                    if (simdSize == 32)
                    {
                        intrinsic = NI_AVX_CompareGreaterThanOrEqual;
                    }
                    else
                    {
                        intrinsic = NI_X86Base_CompareGreaterThanOrEqual;
                    }
                    break;
                }

                case NI_AVX512_CompareLessThanMask:
                {
                    if (simdSize == 32)
                    {
                        if (varTypeIsIntegral(simdBaseType))
                        {
                            intrinsic = NI_AVX2_CompareLessThan;
                        }
                        else
                        {
                            intrinsic = NI_AVX_CompareLessThan;
                        }
                    }
                    else
                    {
                        intrinsic = NI_X86Base_CompareLessThan;
                    }
                    break;
                }

                case NI_AVX512_CompareLessThanOrEqualMask:
                {
                    if (simdSize == 32)
                    {
                        intrinsic = NI_AVX_CompareLessThanOrEqual;
                    }
                    else
                    {
                        intrinsic = NI_X86Base_CompareLessThanOrEqual;
                    }
                    break;
                }

                case NI_AVX512_CompareNotEqualMask:
                {
                    if (simdSize == 32)
                    {
                        intrinsic = NI_AVX_CompareNotEqual;
                    }
                    else
                    {
                        intrinsic = NI_X86Base_CompareNotEqual;
                    }
                    break;
                }

                case NI_AVX512_CompareNotGreaterThanMask:
                {
                    if (simdSize == 32)
                    {
                        intrinsic = NI_AVX_CompareNotGreaterThan;
                    }
                    else
                    {
                        intrinsic = NI_X86Base_CompareNotGreaterThan;
                    }
                    break;
                }

                case NI_AVX512_CompareNotGreaterThanOrEqualMask:
                {
                    if (simdSize == 32)
                    {
                        intrinsic = NI_AVX_CompareNotGreaterThanOrEqual;
                    }
                    else
                    {
                        intrinsic = NI_X86Base_CompareNotGreaterThanOrEqual;
                    }
                    break;
                }

                case NI_AVX512_CompareNotLessThanMask:
                {
                    if (simdSize == 32)
                    {
                        intrinsic = NI_AVX_CompareNotLessThan;
                    }
                    else
                    {
                        intrinsic = NI_X86Base_CompareNotLessThan;
                    }
                    break;
                }

                case NI_AVX512_CompareNotLessThanOrEqualMask:
                {
                    if (simdSize == 32)
                    {
                        intrinsic = NI_AVX_CompareNotLessThanOrEqual;
                    }
                    else
                    {
                        intrinsic = NI_X86Base_CompareNotLessThanOrEqual;
                    }
                    break;
                }

                case NI_AVX512_CompareOrderedMask:
                {
                    if (simdSize == 32)
                    {
                        intrinsic = NI_AVX_CompareOrdered;
                    }
                    else
                    {
                        intrinsic = NI_X86Base_CompareOrdered;
                    }
                    break;
                }

                case NI_AVX512_CompareUnorderedMask:
                {
                    if (simdSize == 32)
                    {
                        intrinsic = NI_AVX_CompareUnordered;
                    }
                    else
                    {
                        intrinsic = NI_X86Base_CompareUnordered;
                    }
                    break;
                }

                default:
                {
                    unreached();
                }
            }

            node->gtType = simdType;
            node->ChangeHWIntrinsicId(intrinsic);

            break;
        }

        case NI_AVX512_ConvertVectorToMask:
        {
            GenTree* op1 = node->Op(1);

            if (parents.Height() > 1)
            {
                parents.Top(1)->ReplaceOperand(use, op1);
            }
            else
            {
                *use = op1;
            }
            BlockRange().Remove(node);

            // Adjust the parent stack
            assert(parents.Top() == node);
            (void)parents.Pop();
            parents.Push(op1);

            break;
        }

        default:
        {
            unreached();
        }
    }
}

//----------------------------------------------------------------------------------------------
// RewriteHWIntrinsicBitwiseOpToNonMask: Rewrites hwintrinsic bitwise operation to its non-mask form
//
//  Arguments:
//    use     - A pointer to the hwintrinsic node
//    parents - A reference to tree walk data providing the context
//    oper    - The operation represented by the hwintrinsic
//
void Rationalizer::RewriteHWIntrinsicBitwiseOpToNonMask(GenTree** use, Compiler::GenTreeStack& parents, genTreeOps oper)
{
    GenTreeHWIntrinsic* node = (*use)->AsHWIntrinsic();
    assert((node->GetOperandCount() == 1) || (node->GetOperandCount() == 2));

    assert(node->TypeIs(TYP_MASK));
    assert(oper != GT_NONE);

    NamedIntrinsic intrinsic    = NI_Illegal;
    var_types      simdBaseType = node->GetSimdBaseType();
    unsigned       simdSize     = node->GetSimdSize();
    var_types      simdType     = Compiler::getSIMDTypeForSize(simdSize);
    const bool     isScalar     = false;

    GenTree*& op1 = node->Op(1);

    parents.Push(op1);
    RewriteHWIntrinsicToNonMask(&op1, parents);
    (void)parents.Pop();

    if (node->GetOperandCount() == 1)
    {
        assert(oper == GT_NOT);

        GenTree* op2 = m_compiler->gtNewAllBitsSetConNode(simdType);
        BlockRange().InsertBefore(node, op2);

        intrinsic = GenTreeHWIntrinsic::GetHWIntrinsicIdForBinOp(m_compiler, GT_XOR, op1, op2, simdBaseType, simdSize,
                                                                 isScalar);

        node->gtType = simdType;
        node->ResetHWIntrinsicId(intrinsic, m_compiler, op1, op2);
    }
    else
    {
        GenTree*& op2 = node->Op(2);

        parents.Push(op2);
        RewriteHWIntrinsicToNonMask(&op2, parents);
        (void)parents.Pop();

        intrinsic =
            GenTreeHWIntrinsic::GetHWIntrinsicIdForBinOp(m_compiler, oper, op1, op2, simdBaseType, simdSize, isScalar);

        node->gtType = simdType;
        node->ChangeHWIntrinsicId(intrinsic);
    }
}

//----------------------------------------------------------------------------------------------
// ShouldRewriteToNonMaskHWIntrinsic: Determines if a node is a hwintrinsic that should be rewritten
//                                    to its non-mask form
//
//  Arguments:
//     node - The node to check
//
// Returns:
//     true if node is a hardware intrinsic node and should be converted to its non-mask form; otherwise false
//
bool Rationalizer::ShouldRewriteToNonMaskHWIntrinsic(GenTree* node)
{
    assert(node->TypeIs(TYP_MASK));

    if (!node->OperIsHWIntrinsic())
    {
        // Nothing to optimize if we don't have a hwintrinsic
        return false;
    }

    GenTreeHWIntrinsic* hwNode    = node->AsHWIntrinsic();
    NamedIntrinsic      intrinsic = hwNode->GetHWIntrinsicId();

    if (hwNode->GetSimdSize() == 64)
    {
        // TYP_SIMD64 comparisons always produce a TYP_MASK
        return false;
    }

    switch (intrinsic)
    {
        case NI_AVX512_AndMask:
        case NI_AVX512_AndNotMask:
        case NI_AVX512_OrMask:
        case NI_AVX512_XorMask:
        {
            // binary bitwise operations should be optimized if both inputs can
            assert(hwNode->GetOperandCount() == 2);
            return ShouldRewriteToNonMaskHWIntrinsic(hwNode->Op(1)) && ShouldRewriteToNonMaskHWIntrinsic(hwNode->Op(2));
        }

        case NI_AVX512_NotMask:
        {
            // unary bitwise operations should be optimized if the input can
            assert(hwNode->GetOperandCount() == 1);
            return ShouldRewriteToNonMaskHWIntrinsic(hwNode->Op(1));
        }

        case NI_AVX512_CompareMask:
        case NI_AVX512_CompareEqualMask:
        case NI_AVX512_CompareGreaterThanMask:
        case NI_AVX512_CompareGreaterThanOrEqualMask:
        case NI_AVX512_CompareLessThanMask:
        case NI_AVX512_CompareLessThanOrEqualMask:
        case NI_AVX512_CompareNotEqualMask:
        case NI_AVX512_CompareNotGreaterThanMask:
        case NI_AVX512_CompareNotGreaterThanOrEqualMask:
        case NI_AVX512_CompareNotLessThanMask:
        case NI_AVX512_CompareNotLessThanOrEqualMask:
        case NI_AVX512_CompareOrderedMask:
        case NI_AVX512_CompareUnorderedMask:
        {
            assert((hwNode->GetOperandCount() == 2) || (hwNode->GetOperandCount() == 3));
            var_types simdBaseType = hwNode->GetSimdBaseType();

            if (varTypeIsFloating(simdBaseType))
            {
                // floating-point comparisons can always be optimized
                return true;
            }

            if (intrinsic == NI_AVX512_CompareEqualMask)
            {
                // equals comparisons can always be optimized
                return true;
            }

            if (varTypeIsUnsigned(simdBaseType))
            {
                // unsigned integer relational comparisons cannot be optimized
                return false;
            }

            if (intrinsic == NI_AVX512_CompareGreaterThanMask)
            {
                // signed integer greater-than comparisons can always be optimized
                return true;
            }

            if (intrinsic == NI_AVX512_CompareLessThanMask)
            {
                // signed integer less-than comparisons can always be optimized
                return true;
            }
            break;
        }

        case NI_AVX512_ConvertVectorToMask:
        {
            return true;
        }

        default:
        {
            break;
        }
    }

    // Other cases cannot be optimized
    return false;
}
#endif // TARGET_XARCH

#if defined(TARGET_ARM64)
//----------------------------------------------------------------------------------------------
// IsHWIntrinsicCmpMaskExtractMsb: Checks if an ExtractMostSignificantBits node consumes a SIMD
// comparison mask.
//
// Arguments:
//    comp         - The compiler instance.
//    node         - The hwintrinsic node.
//    simdBaseType - On success, the unsigned SIMD base type of the reduction; otherwise unchanged.
//
// Return Value:
//    True if the node is an ExtractMostSignificantBits over a SIMD comparison mask.
//
static bool IsHWIntrinsicCmpMaskExtractMsb(Compiler* comp, GenTreeHWIntrinsic* node, var_types* simdBaseType = nullptr)
{
    if (node->GetHWIntrinsicId() != NI_Vector_ExtractMostSignificantBits)
    {
        return false;
    }

    var_types unsignedSimdBaseType = Compiler::getUnsignedSimdBaseType(node->GetSimdBaseType());

    // AdvSimd does not support across or pairwise reductions for 64-bit elements.
    if (unsignedSimdBaseType == TYP_ULONG)
    {
        return false;
    }

    GenTree* op1 = node->Op(1);

    if (!op1->IsVectorPerElementMask(comp, unsignedSimdBaseType, node->GetSimdSize()))
    {
        return false;
    }

    if (simdBaseType != nullptr)
    {
        *simdBaseType = unsignedSimdBaseType;
    }

    return true;
}

//----------------------------------------------------------------------------------------------
// IsPrimitivePopCount: Checks if a node is a primitive PopCount intrinsic.
//
// Arguments:
//    node - The node to check.
//
// Return Value:
//    True if the node is a primitive PopCount intrinsic.
//
static bool IsPrimitivePopCount(GenTree* node)
{
    return node->OperIs(GT_INTRINSIC) && (node->AsIntrinsic()->gtIntrinsicName == NI_PRIMITIVE_PopCount);
}

//----------------------------------------------------------------------------------------------
// IsZeroCount: Checks if a node is a scalar zero-count intrinsic.
//
// Arguments:
//    node - The node to check.
//
// Return Value:
//    True if the node is a TrailingZeroCount or LeadingZeroCount intrinsic.
//
static bool IsZeroCount(GenTree* node)
{
    if (node->OperIs(GT_INTRINSIC))
    {
        return (node->AsIntrinsic()->gtIntrinsicName == NI_PRIMITIVE_TrailingZeroCount) ||
               (node->AsIntrinsic()->gtIntrinsicName == NI_PRIMITIVE_LeadingZeroCount);
    }

    if (node->OperIsHWIntrinsic())
    {
        return node->AsHWIntrinsic()->GetHWIntrinsicId() == NI_ArmBase_LeadingZeroCount;
    }

    return false;
}

//----------------------------------------------------------------------------------------------
// ReplaceHWIntrinsicCmpMaskExtractMsbUse: Replace a scalarized comparison mask extraction with
// the specified replacement node.
//
// Arguments:
//    use         - A pointer to the node being replaced
//    parents     - A reference to tree walk data providing the context
//    oldNode     - The node being replaced
//    replacement - The node that replaces *use
//
static void ReplaceHWIntrinsicCmpMaskExtractMsbUse(GenTree**               use,
                                                   Compiler::GenTreeStack& parents,
                                                   GenTree*                oldNode,
                                                   GenTree*                replacement)
{
    if (parents.Height() > 1)
    {
        parents.Top(1)->ReplaceOperand(use, replacement);
    }
    else
    {
        *use = replacement;
    }

    // Adjust the parent stack
    assert(parents.Top() == oldNode);
    (void)parents.Pop();
    parents.Push(replacement);
}

//----------------------------------------------------------------------------------------------
// ScalarizeHWIntrinsicCmpMaskReduction: Update an ExtractMostSignificantBits node so it scalarizes
// a vector reduction result.
//
// Arguments:
//    node         - The ExtractMostSignificantBits node to update
//    reduction    - The vector reduction node
//    simdBaseType - The SIMD base type of the reduction
//    simdSize     - The SIMD size of the original input
//
static void ScalarizeHWIntrinsicCmpMaskReduction(GenTreeHWIntrinsic* node,
                                                 GenTree*            reduction,
                                                 var_types           simdBaseType,
                                                 unsigned            simdSize)
{
    node->gtType = genActualType(simdBaseType);
    node->ChangeHWIntrinsicId(NI_Vector_ToScalar);
    node->SetSimdSize(8);
    node->SetSimdBaseType(simdBaseType);
    node->Op(1) = reduction;
}

//----------------------------------------------------------------------------------------------
// CreateHWIntrinsicCmpMaskReduction: Create a horizontal reduction of a comparison mask.
//
// Arguments:
//    comp              - The compiler instance
//    blockRange        - The LIR range containing the input
//    op1               - The vector to reduce
//    acrossIntrinsic   - The horizontal reduction intrinsic
//    pairwiseIntrinsic - The pairwise fallback intrinsic for Vector64<uint>
//    simdBaseType      - The SIMD base type of the reduction
//    simdSize          - The SIMD size of the input
//
static GenTree* CreateHWIntrinsicCmpMaskReduction(Compiler*      comp,
                                                  LIR::Range&    blockRange,
                                                  GenTree*       op1,
                                                  NamedIntrinsic acrossIntrinsic,
                                                  NamedIntrinsic pairwiseIntrinsic,
                                                  var_types      simdBaseType,
                                                  unsigned       simdSize)
{
    if ((simdSize == 8) && (simdBaseType == TYP_UINT))
    {
        // Vector64<uint> has only two lanes and AdvSimd does not provide a 2S across form.
        // Use a pairwise reduction with the same vector as both operands instead.

        LIR::Use op1Use;
        LIR::Use::MakeDummyUse(blockRange, op1, &op1Use);

        // The pairwise form consumes op1 twice, so spill it to a temp before cloning the use.
        op1Use.ReplaceWithLclVar(comp);
        op1 = op1Use.Def();

        GenTree* op2 = comp->gtClone(op1);
        blockRange.InsertAfter(op1, op2);

        GenTree* reduction =
            comp->gtNewSimdHWIntrinsicNode(TYP_SIMD8, op1, op2, pairwiseIntrinsic, simdBaseType, simdSize);
        blockRange.InsertAfter(op2, reduction);
        return reduction;
    }

    GenTree* reduction = comp->gtNewSimdHWIntrinsicNode(TYP_SIMD8, op1, acrossIntrinsic, simdBaseType, simdSize);
    blockRange.InsertAfter(op1, reduction);
    return reduction;
}

//----------------------------------------------------------------------------------------------
// RewriteHWIntrinsicCmpMaskExtractMsb:
// Rewrites an ExtractMostSignificantBits operation when the input is known to be a SIMD comparison
// mask and the result is only checked for zero.
//
// Matches:
//    ExtractMostSignificantBits(cmpMask) == 0
//    ExtractMostSignificantBits(cmpMask) != 0
//
// Replaces the ExtractMostSignificantBits with:
//    MaxAcross(cmpMask)
//
// This computes whether any all-bits-set comparison element exists without materializing the full
// bitmask. For Vector64<uint>, the reduction is implemented with MaxPairwise.
//
// Arguments:
//    use     - A pointer to the hwintrinsic node
//    parents - A reference to tree walk data providing the context
//
// Return Value:
//    True if the node was rewritten; otherwise false.
//
bool Rationalizer::RewriteHWIntrinsicCmpMaskExtractMsb(GenTree** use, Compiler::GenTreeStack& parents)
{
    GenTreeHWIntrinsic* node = (*use)->AsHWIntrinsic();

    var_types simdBaseType;
    unsigned  simdSize = node->GetSimdSize();

    if (parents.Height() <= 1)
    {
        return false;
    }

    GenTree* parent = parents.Top(1);

    if (!parent->OperIs(GT_EQ, GT_NE))
    {
        return false;
    }

    GenTree* parentOp1 = parent->gtGetOp1();
    GenTree* parentOp2 = parent->gtGetOp2();

    if (!(((parentOp1 == node) && parentOp2->IsIntegralConst(0)) ||
          ((parentOp2 == node) && parentOp1->IsIntegralConst(0))))
    {
        return false;
    }

    if (!IsHWIntrinsicCmpMaskExtractMsb(m_compiler, node, &simdBaseType))
    {
        return false;
    }

    GenTree* op1 = node->Op(1);

    // A comparison produces elements whose value is either all-bits-set or zero. When the
    // ExtractMostSignificantBits result is only being compared against zero, use a horizontal max
    // reduction to determine if any element was all-bits-set without materializing the full mask.

    op1 = CreateHWIntrinsicCmpMaskReduction(m_compiler, BlockRange(), op1, NI_AdvSimd_Arm64_MaxAcross,
                                            NI_AdvSimd_MaxPairwise, simdBaseType, simdSize);

    ScalarizeHWIntrinsicCmpMaskReduction(node, op1, simdBaseType, simdSize);

    GenTree* castNode = m_compiler->gtNewCastNode(TYP_INT, node, /* isUnsigned */ true, TYP_INT);
    BlockRange().InsertAfter(node, castNode);

    ReplaceHWIntrinsicCmpMaskExtractMsbUse(use, parents, node, castNode);

    return true;
}

//----------------------------------------------------------------------------------------------
// RewriteHWIntrinsicCmpMaskExtractMsbPopCount:
// Rewrites PopCount(ExtractMostSignificantBits(...)) when the input is known to be a SIMD
// comparison mask.
//
// Matches:
//    PopCount(ExtractMostSignificantBits(cmpMask))
//
// Replaces it with:
//    AddAcross(ShiftRightLogical(cmpMask, elementBits - 1))
//
// This converts each all-bits-set comparison element to 1, each zero element to 0, then horizontally
// sums those per-element counts. For Vector64<uint>, the reduction is implemented with AddPairwise.
//
// Arguments:
//    use     - A pointer to the intrinsic node
//    parents - A reference to tree walk data providing the context
//
// Return Value:
//    True if the node was rewritten; otherwise false.
//
bool Rationalizer::RewriteHWIntrinsicCmpMaskExtractMsbPopCount(GenTree** use, Compiler::GenTreeStack& parents)
{
    GenTreeIntrinsic* popCount = (*use)->AsIntrinsic();
    assert(popCount->gtIntrinsicName == NI_PRIMITIVE_PopCount);

    GenTree* extract = popCount->gtGetOp1();

    if (!extract->OperIsHWIntrinsic())
    {
        return false;
    }

    GenTreeHWIntrinsic* extractNode = extract->AsHWIntrinsic();
    var_types           simdBaseType;

    if (!IsHWIntrinsicCmpMaskExtractMsb(m_compiler, extractNode, &simdBaseType))
    {
        return false;
    }

    unsigned simdSize       = extractNode->GetSimdSize();
    unsigned elementBitSize = genTypeSize(simdBaseType) * BITS_PER_BYTE;

    // A comparison produces elements whose value is either all-bits-set or zero. For a Count-style
    // consumer, normalize each element to one or zero and then horizontally sum the elements.

    GenTree* op1 = extractNode->Op(1);

    GenTree* shiftAmount = m_compiler->gtNewIconNode(elementBitSize - 1);
    BlockRange().InsertAfter(op1, shiftAmount);

    GenTree* shift = m_compiler->gtNewSimdHWIntrinsicNode(Compiler::getSIMDTypeForSize(simdSize), op1, shiftAmount,
                                                          NI_AdvSimd_ShiftRightLogical, simdBaseType, simdSize);
    BlockRange().InsertAfter(shiftAmount, shift);
    op1 = shift;

    op1 = CreateHWIntrinsicCmpMaskReduction(m_compiler, BlockRange(), op1, NI_AdvSimd_Arm64_AddAcross,
                                            NI_AdvSimd_AddPairwise, simdBaseType, simdSize);

    ScalarizeHWIntrinsicCmpMaskReduction(extractNode, op1, simdBaseType, simdSize);

    GenTree* castNode = m_compiler->gtNewCastNode(TYP_INT, extractNode, /* isUnsigned */ true, TYP_INT);
    BlockRange().InsertAfter(extractNode, castNode);

    BlockRange().Remove(popCount);

    ReplaceHWIntrinsicCmpMaskExtractMsbUse(use, parents, popCount, castNode);

    return true;
}

//----------------------------------------------------------------------------------------------
// RewriteHWIntrinsicCmpMaskExtractMsbZeroCount:
// Rewrites TrailingZeroCount(ExtractMostSignificantBits(...)) and
// LeadingZeroCount(ExtractMostSignificantBits(...)) when the input is known to be a SIMD comparison mask.
//
// Matches:
//    TrailingZeroCount(ExtractMostSignificantBits(cmpMask))
//    LeadingZeroCount(ExtractMostSignificantBits(cmpMask))
//
// Replaces it with:
//    TrailingZeroCount: MinAcross(BitwiseSelect(cmpMask, IndexVector, SentinelVector)) - 1
//    LeadingZeroCount:  MinAcross(BitwiseSelect(cmpMask, IndexVector, SentinelVector))
//
// For TrailingZeroCount, IndexVector holds one-based element indexes and SentinelVector holds 33.
// The selected minimum is therefore the first matching element index plus one, or 33 if no element
// matched. Subtracting one preserves the zero-mask result of 32.
//
// For LeadingZeroCount, IndexVector holds 31 minus the element index and SentinelVector holds 32.
// The selected minimum is therefore the leading-zero-count result directly, including 32 for the
// zero-mask case. For Vector64<uint>, the reduction is implemented with MinPairwise.
//
// Arguments:
//    use     - A pointer to the intrinsic node
//    parents - A reference to tree walk data providing the context
//
// Return Value:
//    True if the node was rewritten; otherwise false.
//
bool Rationalizer::RewriteHWIntrinsicCmpMaskExtractMsbZeroCount(GenTree** use, Compiler::GenTreeStack& parents)
{
    GenTree* zeroCount = *use;
    assert(IsZeroCount(zeroCount));

    const bool isTrailingZeroCount = zeroCount->OperIs(GT_INTRINSIC) &&
                                     (zeroCount->AsIntrinsic()->gtIntrinsicName == NI_PRIMITIVE_TrailingZeroCount);

    GenTree* extract = zeroCount->OperIs(GT_INTRINSIC) ? zeroCount->gtGetOp1() : zeroCount->AsHWIntrinsic()->Op(1);

    if (!extract->OperIsHWIntrinsic())
    {
        return false;
    }

    GenTreeHWIntrinsic* extractNode = extract->AsHWIntrinsic();
    var_types           simdBaseType;

    if (!IsHWIntrinsicCmpMaskExtractMsb(m_compiler, extractNode, &simdBaseType))
    {
        return false;
    }

    unsigned  simdSize = extractNode->GetSimdSize();
    var_types simdType = Compiler::getSIMDTypeForSize(simdSize);

    // A comparison produces elements whose value is either all-bits-set or zero. Select an element
    // index value when the comparison is true and a sentinel when false. The horizontal min reduction
    // then finds the zero-count result directly or with a final subtract, as described above.

    GenTree* op1 = extractNode->Op(1);

    GenTreeVecCon* indexVec = m_compiler->gtNewVconNode(simdType);
    GenTreeVecCon* otherVec = m_compiler->gtNewVconNode(simdType);

    const unsigned elementSize  = genTypeSize(simdBaseType);
    const unsigned elementCount = simdSize / elementSize;

    for (unsigned index = 0; index < elementCount; index++)
    {
        switch (simdBaseType)
        {
            case TYP_UBYTE:
            {
                indexVec->gtSimdVal.u8[index] = static_cast<uint8_t>(isTrailingZeroCount ? index + 1 : 31 - index);
                otherVec->gtSimdVal.u8[index] = static_cast<uint8_t>(isTrailingZeroCount ? 33 : 32);
                break;
            }

            case TYP_USHORT:
            {
                indexVec->gtSimdVal.u16[index] = static_cast<uint16_t>(isTrailingZeroCount ? index + 1 : 31 - index);
                otherVec->gtSimdVal.u16[index] = static_cast<uint16_t>(isTrailingZeroCount ? 33 : 32);
                break;
            }

            case TYP_UINT:
            {
                indexVec->gtSimdVal.u32[index] = static_cast<uint32_t>(isTrailingZeroCount ? index + 1 : 31 - index);
                otherVec->gtSimdVal.u32[index] = static_cast<uint32_t>(isTrailingZeroCount ? 33 : 32);
                break;
            }

            default:
            {
                unreached();
            }
        }
    }

    BlockRange().InsertAfter(op1, indexVec);
    BlockRange().InsertAfter(indexVec, otherVec);

    GenTree* select = m_compiler->gtNewSimdCndSelNode(simdType, op1, indexVec, otherVec, simdBaseType, simdSize);
    BlockRange().InsertAfter(otherVec, select);
    op1 = select;

    op1 = CreateHWIntrinsicCmpMaskReduction(m_compiler, BlockRange(), op1, NI_AdvSimd_Arm64_MinAcross,
                                            NI_AdvSimd_MinPairwise, simdBaseType, simdSize);

    ScalarizeHWIntrinsicCmpMaskReduction(extractNode, op1, simdBaseType, simdSize);

    GenTree* castNode = m_compiler->gtNewCastNode(TYP_INT, extractNode, /* isUnsigned */ true, TYP_INT);
    BlockRange().InsertAfter(extractNode, castNode);

    GenTree* result = castNode;

    if (isTrailingZeroCount)
    {
        GenTree* one = m_compiler->gtNewIconNode(1);
        BlockRange().InsertAfter(castNode, one);

        result = m_compiler->gtNewOperNode(GT_SUB, TYP_INT, castNode, one);
        BlockRange().InsertAfter(one, result);
    }

    BlockRange().Remove(zeroCount);

    ReplaceHWIntrinsicCmpMaskExtractMsbUse(use, parents, zeroCount, result);

    return true;
}
#endif // TARGET_ARM64

//----------------------------------------------------------------------------------------------
// RewriteHWIntrinsicExtractMsb: Rewrites a hwintrinsic ExtractMostSignificantBytes operation
//
// Arguments:
//    use     - A pointer to the hwintrinsic node
//    parents - A reference to tree walk data providing the context
//
void Rationalizer::RewriteHWIntrinsicExtractMsb(GenTree** use, Compiler::GenTreeStack& parents)
{
    GenTreeHWIntrinsic* node = (*use)->AsHWIntrinsic();

    NamedIntrinsic intrinsic    = node->GetHWIntrinsicId();
    var_types      simdBaseType = node->GetSimdBaseType();
    unsigned       simdSize     = node->GetSimdSize();
    var_types      simdType     = Compiler::getSIMDTypeForSize(simdSize);

    GenTree* op1 = node->Op(1);

#if defined(TARGET_ARM64)
    if (RewriteHWIntrinsicCmpMaskExtractMsb(use, parents))
    {
        return;
    }

    if ((parents.Height() > 1) && (IsPrimitivePopCount(parents.Top(1)) || IsZeroCount(parents.Top(1))) &&
        IsHWIntrinsicCmpMaskExtractMsb(m_compiler, node))
    {
        return;
    }

    // ARM64 doesn't have a single instruction that performs the behavior so we'll emulate it instead.
    // To do this, we effectively perform the following steps:
    // 1. tmp = input & 0x80         ; and the input to clear all but the most significant bit
    // 2. tmp = tmp >> index         ; right shift each element by its index
    // 3. tmp = sum(tmp)             ; sum the elements together

    GenTreeVecCon* vecCon2 = m_compiler->gtNewVconNode(simdType);
    GenTreeVecCon* vecCon3 = m_compiler->gtNewVconNode(simdType);

    switch (simdBaseType)
    {
        case TYP_BYTE:
        case TYP_UBYTE:
        {
            simdBaseType = TYP_UBYTE;

            vecCon2->gtSimdVal.u64[0] = 0x8080808080808080;
            vecCon3->gtSimdVal.u64[0] = 0x00FFFEFDFCFBFAF9;

            if (simdSize == 16)
            {
                vecCon2->gtSimdVal.u64[1] = 0x8080808080808080;
                vecCon3->gtSimdVal.u64[1] = 0x00FFFEFDFCFBFAF9;
            }
            break;
        }

        case TYP_SHORT:
        case TYP_USHORT:
        {
            simdBaseType = TYP_USHORT;

            vecCon2->gtSimdVal.u64[0] = 0x8000800080008000;
            vecCon3->gtSimdVal.u64[0] = 0xFFF4FFF3FFF2FFF1;

            if (simdSize == 16)
            {
                vecCon2->gtSimdVal.u64[1] = 0x8000800080008000;
                vecCon3->gtSimdVal.u64[1] = 0xFFF8FFF7FFF6FFF5;
            }
            break;
        }

        case TYP_INT:
        case TYP_UINT:
        case TYP_FLOAT:
        {
            simdBaseType = TYP_INT;

            vecCon2->gtSimdVal.u64[0] = 0x8000000080000000;
            vecCon3->gtSimdVal.u64[0] = 0xFFFFFFE2FFFFFFE1;

            if (simdSize == 16)
            {
                vecCon2->gtSimdVal.u64[1] = 0x8000000080000000;
                vecCon3->gtSimdVal.u64[1] = 0xFFFFFFE4FFFFFFE3;
            }
            break;
        }

        case TYP_LONG:
        case TYP_ULONG:
        case TYP_DOUBLE:
        {
            simdBaseType = TYP_LONG;

            vecCon2->gtSimdVal.u64[0] = 0x8000000000000000;
            vecCon3->gtSimdVal.u64[0] = 0xFFFFFFFFFFFFFFC1;

            if (simdSize == 16)
            {
                vecCon2->gtSimdVal.u64[1] = 0x8000000000000000;
                vecCon3->gtSimdVal.u64[1] = 0xFFFFFFFFFFFFFFC2;
            }
            break;
        }

        default:
        {
            unreached();
        }
    }

    BlockRange().InsertAfter(op1, vecCon2);
    GenTree* tmp = m_compiler->gtNewSimdBinOpNode(GT_AND, simdType, op1, vecCon2, simdBaseType, simdSize);
    BlockRange().InsertAfter(vecCon2, tmp);
    op1 = tmp;

    if ((simdSize == 8) && varTypeIsLong(simdBaseType))
    {
        intrinsic = NI_AdvSimd_ShiftLogicalScalar;
    }
    else
    {
        intrinsic = NI_AdvSimd_ShiftLogical;
    }

    BlockRange().InsertAfter(op1, vecCon3);
    tmp = m_compiler->gtNewSimdHWIntrinsicNode(simdType, op1, vecCon3, intrinsic, simdBaseType, simdSize);
    BlockRange().InsertAfter(vecCon3, tmp);
    op1 = tmp;

    if (varTypeIsByte(simdBaseType) && (simdSize == 16))
    {
        // For byte/sbyte, we also need to handle the fact that we can only shift by up to 8
        // but for Vector128, we have 16 elements to handle. In that scenario, we will widen
        // to ushort and combine the lower/upper halves.

        LIR::Use op1Use;
        LIR::Use::MakeDummyUse(BlockRange(), op1, &op1Use);

        op1Use.ReplaceWithLclVar(m_compiler);
        op1 = op1Use.Def();

        GenTree* op2 = m_compiler->gtClone(op1);
        BlockRange().InsertAfter(op1, op2);

        tmp = m_compiler->gtNewSimdHWIntrinsicNode(simdType, op1, NI_AdvSimd_ZeroExtendWideningUpper, simdBaseType, 16);
        BlockRange().InsertBefore(op2, tmp);
        op1 = tmp;

        GenTree* icon = m_compiler->gtNewIconNode(8);
        BlockRange().InsertBefore(op2, icon);

        tmp = m_compiler->gtNewSimdBinOpNode(GT_LSH, simdType, op1, icon, TYP_USHORT, simdSize);
        BlockRange().InsertBefore(op2, tmp);
        op1 = tmp;

        tmp = m_compiler->gtNewSimdGetLowerNode(TYP_SIMD8, op2, simdBaseType, 16);
        BlockRange().InsertAfter(op2, tmp);
        op2 = tmp;

        tmp = m_compiler->gtNewSimdHWIntrinsicNode(simdType, op1, op2, NI_AdvSimd_AddWideningLower, simdBaseType, 8);
        tmp->AsHWIntrinsic()->SetAuxiliaryType(TYP_USHORT);
        BlockRange().InsertAfter(op2, tmp);
        op1 = tmp;

        simdBaseType = TYP_USHORT;
    }

    // Sum the elements

    if (!varTypeIsLong(simdBaseType))
    {
        if ((simdSize == 8) && ((simdBaseType == TYP_INT) || (simdBaseType == TYP_UINT)))
        {
            LIR::Use op1Use;
            LIR::Use::MakeDummyUse(BlockRange(), op1, &op1Use);

            op1Use.ReplaceWithLclVar(m_compiler);
            op1 = op1Use.Def();

            GenTree* op2 = m_compiler->gtClone(op1);
            BlockRange().InsertAfter(op1, op2);

            tmp = m_compiler->gtNewSimdHWIntrinsicNode(TYP_SIMD8, op1, op2, NI_AdvSimd_AddPairwise, simdBaseType,
                                                       simdSize);
            BlockRange().InsertAfter(op2, tmp);
            op1 = tmp;
        }
        else
        {
            tmp = m_compiler->gtNewSimdHWIntrinsicNode(TYP_SIMD8, op1, NI_AdvSimd_Arm64_AddAcross, simdBaseType,
                                                       simdSize);
            BlockRange().InsertAfter(op1, tmp);
            op1 = tmp;
        }
    }
    else if (simdSize == 16)
    {
        tmp = m_compiler->gtNewSimdHWIntrinsicNode(TYP_SIMD8, op1, NI_AdvSimd_Arm64_AddPairwiseScalar, simdBaseType,
                                                   simdSize);
        BlockRange().InsertAfter(op1, tmp);
        op1 = tmp;
    }

    node->gtType = genActualType(simdBaseType);
    node->ChangeHWIntrinsicId(NI_Vector_ToScalar);
    node->SetSimdSize(8);
    node->SetSimdBaseType(simdBaseType);
    node->Op(1) = op1;

    if ((simdBaseType != TYP_INT) && (simdBaseType != TYP_UINT))
    {
        GenTree* castNode = m_compiler->gtNewCastNode(TYP_INT, node, /* isUnsigned */ true, TYP_INT);
        BlockRange().InsertAfter(node, castNode);

        if (parents.Height() > 1)
        {
            parents.Top(1)->ReplaceOperand(use, castNode);
        }
        else
        {
            *use = castNode;
        }

        // Adjust the parent stack
        assert(parents.Top() == node);
        (void)parents.Pop();
        parents.Push(castNode);
    }
#elif defined(TARGET_XARCH)
    simdBaseType = varTypeIsUnsigned(simdBaseType) ? TYP_UBYTE : TYP_BYTE;

    // We want to tightly pack the most significant byte of each short/ushort
    // and then zero the tightly packed least significant bytes
    //
    // The most significant bit being set means zero the value

    simd_t simdVal = {};

    simdVal.u64[0] = 0x0F0D0B0907050301;
    simdVal.u64[1] = 0x8080808080808080;

    NamedIntrinsic shuffleIntrinsic = NI_Illegal;

    if (simdSize == 32)
    {
        // Vector256 works on 2x128-bit lanes, so repeat the same indices for the upper lane

        simdVal.u64[2] = 0x0F0D0B0907050301;
        simdVal.u64[3] = 0x8080808080808080;

        shuffleIntrinsic = NI_AVX2_Shuffle;
    }
    else
    {
        shuffleIntrinsic = NI_X86Base_Shuffle;
    }

    GenTree* op2 = m_compiler->gtNewVconNode(simdType);
    memcpy(&op2->AsVecCon()->gtSimdVal, &simdVal, simdSize);
    BlockRange().InsertAfter(op1, op2);

    GenTree* tmp = m_compiler->gtNewSimdHWIntrinsicNode(simdType, op1, op2, shuffleIntrinsic, simdBaseType, simdSize);
    BlockRange().InsertAfter(op2, tmp);
    op1 = tmp;

    if (simdSize == 32)
    {
        var_types simdOtherType;

        // Since Vector256 is 2x128-bit lanes we need a full width permutation so we get the lower
        // 64-bits of each lane next to eachother. The upper bits should be zero, but also don't
        // matter so we can also then simplify down to a 128-bit move mask.

        simdOtherType = (simdBaseType == TYP_UBYTE) ? TYP_ULONG : TYP_LONG;

        GenTree* icon = m_compiler->gtNewIconNode(0xD8);
        BlockRange().InsertAfter(op1, icon);

        tmp = m_compiler->gtNewSimdHWIntrinsicNode(simdType, op1, icon, NI_AVX2_Permute4x64, simdOtherType, simdSize);
        BlockRange().InsertAfter(icon, tmp);
        op1 = tmp;

        simdType = TYP_SIMD16;

        tmp = m_compiler->gtNewSimdGetLowerNode(simdType, op1, simdBaseType, simdSize);
        BlockRange().InsertAfter(op1, tmp);
        op1 = tmp;

        simdSize = 16;
    }

    node->ChangeHWIntrinsicId(NI_X86Base_MoveMask);
    node->SetSimdSize(simdSize);
    node->SetSimdBaseType(simdBaseType);
    node->Op(1) = op1;
#else
    unreached();
#endif
}
#endif // FEATURE_HW_INTRINSICS

//------------------------------------------------------------------------
// FoldNegatedAddend: Fold an unchecked integer negation after CSE has had a chance to share it.
void Rationalizer::FoldNegatedAddend(GenTreeOp* node)
{
    if (!node->TypeIs(TYP_INT, TYP_LONG) || node->gtOverflow() || node->gtSetFlags() || node->IsPartOfAddressMode())
    {
        return;
    }

    GenTree* lhs = node->gtOp1;
    GenTree* rhs = node->gtOp2;
    if (lhs->TypeIs(node->TypeGet()) && rhs->TypeIs(node->TypeGet()))
    {
        const bool leftNeg = node->OperIs(GT_ADD) && lhs->OperIs(GT_NEG) && !rhs->OperIs(GT_NEG);
        GenTree*   neg     = leftNeg ? lhs : rhs;
        if (neg->OperIs(GT_NEG) && !neg->gtSetFlags() && neg->gtGetOp1()->TypeIs(node->TypeGet()))
        {
            GenTree* other = leftNeg ? rhs : lhs;
#ifdef TARGET_XARCH
            // ADD can encode a constant addend directly. Forming constant - value would require
            // loading the constant into a register to use as the destination of SUB.
            if (node->OperIs(GT_ADD) && other->IsIntegralConst())
            {
                return;
            }
#endif
            // Removing NEG can extend the lifetime of its operand across the other subtree.
            if ((leftNeg != node->IsReverseOp()) && !m_compiler->gtCanReorderWithoutTemp(neg, other))
            {
                return;
            }

            if (leftNeg)
            {
                node->gtOp1 = rhs;
                node->gtFlags ^= GTF_REVERSE_OPS;
            }
            node->gtOp2 = neg->gtGetOp1();
            node->ChangeOper(node->OperIs(GT_ADD) ? GT_SUB : GT_ADD);
            BlockRange().Remove(neg);
            return;
        }
    }

    // Reassociation can leave (x + -y) + c. Form (x + c) - y, retaining the relative order of x and y.
    if (!node->OperIs(GT_ADD) || !lhs->OperIs(GT_ADD) || !rhs->IsCnsIntOrI() || lhs->gtOverflow() ||
        lhs->gtSetFlags() || !lhs->TypeIs(node->TypeGet()) || !rhs->TypeIs(node->TypeGet()) || rhs->IsIconHandle() ||
        rhs->AsIntCon()->GetFieldSeq() != nullptr || lhs->IsPartOfAddressMode())
    {
        return;
    }

    GenTree* value = lhs->gtGetOp1();
    GenTree* neg   = lhs->gtGetOp2();
    if (value->OperIs(GT_NEG))
    {
        std::swap(value, neg);
    }
    if (!neg->OperIs(GT_NEG) || neg->gtSetFlags() || genActualType(value) != node->TypeGet() ||
        genActualType(neg) != node->TypeGet())
    {
        return;
    }

    const bool negFirst = (lhs->gtGetOp1() == neg) != lhs->IsReverseOp();
    if (negFirst && !m_compiler->gtCanReorderWithoutTemp(neg, value))
    {
        return;
    }

    BlockRange().Remove(neg);
    BlockRange().Remove(rhs);
    BlockRange().Remove(lhs);
    BlockRange().InsertAfter(value, rhs, lhs);

    lhs->AsOp()->gtOp1 = value;
    lhs->AsOp()->gtOp2 = rhs;
    lhs->ClearReverseOp();
    lhs->ClearVN();
    lhs->SetAllEffectsFlags(value, rhs);
    node->gtOp2 = neg->gtGetOp1();
    node->ChangeOper(GT_SUB);
    node->ClearReverseOp();
    if (negFirst)
    {
        node->SetReverseOp();
    }
}

#ifdef TARGET_ARM64
// RewriteSubLshDiv: Possibly rewrite a SubLshDiv node into a Mod.
//
// Arguments:
//    use - A use of a node.
//
// Transform: a - (a / cns) << shift  =>  a % cns
//            where cns is a signed integer constant that is a power of 2.
// We do this transformation because Lowering has a specific optimization
// for 'a % cns' that is not easily reduced by other means.
//
void Rationalizer::RewriteSubLshDiv(GenTree** use)
{
    if (!m_compiler->opts.OptimizationEnabled())
        return;

    GenTree* const node = *use;

    if (!node->OperIs(GT_SUB))
        return;

    GenTree* op1 = node->gtGetOp1();
    GenTree* op2 = node->gtGetOp2();

    if (!(node->TypeIs(TYP_INT, TYP_LONG) && op1->OperIs(GT_LCL_VAR)))
        return;

    if (!op2->OperIs(GT_LSH))
        return;

    GenTree* lsh   = op2;
    GenTree* div   = lsh->gtGetOp1();
    GenTree* shift = lsh->gtGetOp2();
    if (div->OperIs(GT_DIV) && shift->IsIntegralConst())
    {
        GenTree* a   = div->gtGetOp1();
        GenTree* cns = div->gtGetOp2();
        if (a->OperIs(GT_LCL_VAR) && cns->IsIntegralConstPow2() &&
            op1->AsLclVar()->GetLclNum() == a->AsLclVar()->GetLclNum())
        {
            size_t shiftValue = shift->AsIntConCommon()->IntegralValue();
            size_t cnsValue   = cns->AsIntConCommon()->IntegralValue();
            if ((cnsValue >> shiftValue) == 1)
            {
                node->ChangeOper(GT_MOD);
                node->AsOp()->gtOp2 = cns;
                BlockRange().Remove(lsh);
                BlockRange().Remove(div);
                BlockRange().Remove(a);
                BlockRange().Remove(shift);
            }
        }
    }
}
#endif

#ifdef DEBUG

void Rationalizer::ValidateStatement(Statement* stmt, BasicBlock* block)
{
    DBEXEC(TRUE, JitTls::GetCompiler()->fgDebugCheckNodeLinks(block, stmt));
}

// sanity checks that apply to all kinds of IR
void Rationalizer::SanityCheck()
{
    // TODO: assert(!IsLIR());
    for (BasicBlock* const block : m_compiler->Blocks())
    {
        for (Statement* const stmt : block->Statements())
        {
            ValidateStatement(stmt, block);
        }
    }
}

void Rationalizer::SanityCheckRational()
{
    // TODO-Cleanup : check that the tree is rational here
    // then do normal checks
    SanityCheck();
}

#endif // DEBUG

Compiler::fgWalkResult Rationalizer::RewriteNode(GenTree** useEdge, Compiler::GenTreeStack& parentStack)
{
    assert(useEdge != nullptr);

    GenTree* node = *useEdge;
    assert(node != nullptr);

    // Clear the REVERSE_OPS flag on the current node.
    node->gtFlags &= ~GTF_REVERSE_OPS;

    LIR::Use use;
    if (parentStack.Height() < 2)
    {
        LIR::Use::MakeDummyUse(BlockRange(), *useEdge, &use);
    }
    else
    {
        use = LIR::Use(BlockRange(), useEdge, parentStack.Top(1));
    }

    assert(node == use.Def());
    switch (node->OperGet())
    {
        case GT_LCL_FLD:
            if (use.IsDummyUse())
            {
                // This read has not been recorded, so remove it without forgetting it.
                BlockRange().Remove(node);
                return Compiler::WALK_CONTINUE;
            }
            FALLTHROUGH;

        case GT_STORE_LCL_VAR:
        case GT_STORE_LCL_FLD:
        case GT_LCL_ADDR:
            if (m_parameterUses != nullptr)
            {
                RecordParameterUse(node);
            }
            break;

        case GT_CALL:
            // In linear order we no longer need to retain the stores in early
            // args as these have now been sequenced.
            for (CallArg& arg : node->AsCall()->gtArgs.EarlyArgs())
            {
                if (arg.GetLateNode() != nullptr)
                {
                    if (arg.GetEarlyNode()->IsValue())
                    {
                        arg.GetEarlyNode()->SetUnusedValue();
                    }
                    arg.SetEarlyNode(nullptr);
                }
            }

#ifdef DEBUG
            // The above means that all argument nodes are now true arguments.
            for (CallArg& arg : node->AsCall()->gtArgs.Args())
            {
                assert((arg.GetEarlyNode() == nullptr) != (arg.GetLateNode() == nullptr));
            }
#endif
            break;

        case GT_BOX:
        case GT_ARR_ADDR:
            // BOX/ARR_ADDR are "passthrough" nodes,
            // and at this point we no longer need them.
            if (node->gtGetOp1() != nullptr)
            {
                use.ReplaceWith(node->gtGetOp1());
                BlockRange().Remove(node);
                node = node->gtGetOp1();
            }
            break;

        case GT_GCPOLL:
        {
            // GCPOLL is essentially a no-op, we used it as a hint for fgCreateGCPoll
            node->gtBashToNOP();
            return Compiler::WALK_CONTINUE;
        }

        case GT_COMMA:
        {
            GenTree*           op1         = node->gtGetOp1();
            bool               isClosed    = false;
            unsigned           sideEffects = 0;
            LIR::ReadOnlyRange lhsRange    = BlockRange().GetTreeRange(op1, &isClosed, &sideEffects);

            if ((sideEffects & GTF_ALL_EFFECT) == 0)
            {
                // The LHS has no side effects. Remove it.
                // All transformations on pure trees keep their operands in LIR
                // and should not violate tree order.
                assert(isClosed);

                ForgetParameterUses(lhsRange);
                BlockRange().Delete(m_compiler, m_block, std::move(lhsRange));
            }
            else if (op1->IsValue())
            {
                op1->SetUnusedValue();
            }

            BlockRange().Remove(node);

            GenTree* replacement = node->gtGetOp2();
            if (!use.IsDummyUse())
            {
                use.ReplaceWith(replacement);
                node = replacement;
            }
            else
            {
                // This is a top-level comma. If the RHS has no side effects we can remove
                // it as well.
                bool               isClosed    = false;
                unsigned           sideEffects = 0;
                LIR::ReadOnlyRange rhsRange    = BlockRange().GetTreeRange(replacement, &isClosed, &sideEffects);

                if ((sideEffects & GTF_ALL_EFFECT) == 0)
                {
                    // All transformations on pure trees keep their operands in
                    // LIR and should not violate tree order.
                    assert(isClosed);

                    ForgetParameterUses(rhsRange);
                    BlockRange().Delete(m_compiler, m_block, std::move(rhsRange));
                }
                else
                {
                    node = replacement;
                }
            }
        }
        break;

        case GT_INTRINSIC:
            // Non-target intrinsics should have already been rewritten back into user calls.
            assert(m_compiler->IsTargetIntrinsic(node->AsIntrinsic()->gtIntrinsicName));
#if defined(TARGET_ARM64) && defined(FEATURE_HW_INTRINSICS)
            if (node->AsIntrinsic()->gtIntrinsicName == NI_PRIMITIVE_PopCount)
            {
                if (RewriteHWIntrinsicCmpMaskExtractMsbPopCount(useEdge, parentStack))
                {
                    node = *useEdge;
                }
            }
            else if ((node->AsIntrinsic()->gtIntrinsicName == NI_PRIMITIVE_TrailingZeroCount) ||
                     (node->AsIntrinsic()->gtIntrinsicName == NI_PRIMITIVE_LeadingZeroCount))
            {
                if (RewriteHWIntrinsicCmpMaskExtractMsbZeroCount(useEdge, parentStack))
                {
                    node = *useEdge;
                }
            }
#endif // TARGET_ARM64 && FEATURE_HW_INTRINSICS
            break;

#if defined(FEATURE_HW_INTRINSICS)
        case GT_HWINTRINSIC:
#if defined(TARGET_ARM64)
            if (IsZeroCount(node))
            {
                if (RewriteHWIntrinsicCmpMaskExtractMsbZeroCount(useEdge, parentStack))
                {
                    node = *useEdge;
                    break;
                }
            }
#endif // TARGET_ARM64
            RewriteHWIntrinsic(useEdge, parentStack);
            break;
#endif // FEATURE_HW_INTRINSICS

        case GT_CAST:
            if (node->AsCast()->CastOp()->OperIsSimple())
            {
                m_compiler->fgSimpleLowerCastOfSmpOp(BlockRange(), node->AsCast());
            }
            break;

        case GT_BSWAP16:
            if (node->gtGetOp1()->OperIs(GT_CAST))
            {
                m_compiler->fgSimpleLowerBswap16(BlockRange(), node);
            }
            break;

        default:
            // Check that we don't have nodes not allowed in HIR here.
            assert((node->DebugOperKind() & DBK_NOTHIR) == 0);
            break;
    }

    // Do some extra processing on top-level nodes to remove unused local reads.
    if (node->OperIsLocalRead())
    {
        if (use.IsDummyUse())
        {
            ForgetParameterUses(LIR::ReadOnlyRange(node, node));
            BlockRange().Remove(node);
        }
        else
        {
            // Local reads are side-effect-free; clear any flags leftover from frontend transformations.
            node->gtFlags &= ~GTF_ALL_EFFECT;
        }
    }
    else
    {
        if (node->IsValue() && use.IsDummyUse())
        {
            node->SetUnusedValue();
        }

        if (node->TypeIs(TYP_LONG))
        {
            m_compiler->compLongUsed = true;
        }
    }

    return Compiler::WALK_CONTINUE;
}

// Rewrite intrinsics that are not supported by the target back into user calls.
// This needs to be done before the transition to LIR because it relies on the use
// of fgMorphArgs, which is designed to operate on HIR. Once this is done for a
// particular statement, link that statement's nodes into the current basic block.
Compiler::fgWalkResult Rationalizer::RationalizeVisitor::PreOrderVisit(GenTree** use, GenTree* user)
{
    GenTree* const node = *use;

    if (node->OperIs(GT_ADD, GT_SUB) && m_compiler->opts.OptimizationEnabled())
    {
        m_rationalizer.FoldNegatedAddend(node->AsOp());
    }

    if (node->OperIs(GT_INTRINSIC))
    {
        if (m_rationalizer.m_compiler->IsIntrinsicImplementedByUserCall(node->AsIntrinsic()->gtIntrinsicName))
        {
            m_rationalizer.RewriteIntrinsicAsUserCall(use, this->m_ancestors);
        }
    }
#if defined(FEATURE_HW_INTRINSICS)
    else if (node->OperIsHWIntrinsic())
    {
        if (node->AsHWIntrinsic()->IsUserCall())
        {
            m_rationalizer.RewriteHWIntrinsicAsUserCall(use, this->m_ancestors, this);
        }
    }
#endif // FEATURE_HW_INTRINSICS

#ifdef TARGET_ARM64
    if (node->OperIs(GT_SUB))
    {
        m_rationalizer.RewriteSubLshDiv(use);
    }
#endif

    return Compiler::WALK_CONTINUE;
}

// Rewrite HIR nodes into LIR nodes.
Compiler::fgWalkResult Rationalizer::RationalizeVisitor::PostOrderVisit(GenTree** use, GenTree* user)
{
    return m_rationalizer.RewriteNode(use, this->m_ancestors);
}

//------------------------------------------------------------------------
// DoPhase: Run the rationalize over the method IR.
//
// Returns:
//    PhaseStatus indicating, what, if anything, was modified
//
PhaseStatus Rationalizer::DoPhase()
{
    DBEXEC(TRUE, SanityCheck());

    bool mapParameters =
        m_compiler->opts.OptimizationEnabled() && !m_compiler->opts.IsOSR() && (m_compiler->info.compArgsCount > 0);
#ifdef TARGET_ARM
    // The profiler hook on arm32 does not preserve incoming argument registers.
    mapParameters &= !m_compiler->compIsProfilerHookNeeded();
#endif
    if (mapParameters)
    {
        m_parameterUses = new (m_compiler, CMK_ABI) ParameterUses* [m_compiler->info.compArgsCount] {};
    }

    m_compiler->compCurBB = nullptr;
    m_compiler->fgOrder   = Compiler::FGOrderLinear;

    RationalizeVisitor visitor(*this);
    for (BasicBlock* const block : m_compiler->Blocks())
    {
        m_compiler->compCurBB = block;
        m_block               = block;

        block->MakeLIR(nullptr, nullptr);

        // Establish the first and last nodes for the block. This is necessary in order for the LIR
        // utilities that hang off the BasicBlock type to work correctly.
        Statement* firstStatement = block->firstStmt();
        if (firstStatement == nullptr)
        {
            // No statements in this block; skip it.
            continue;
        }

        for (Statement* const statement : block->Statements())
        {
            assert(statement->GetTreeList() != nullptr);
            assert(statement->GetTreeList()->gtPrev == nullptr);
            assert(statement->GetRootNode() != nullptr);
            assert(statement->GetRootNode()->gtNext == nullptr);

            if (!statement->IsPhiDefnStmt()) // Note that we get rid of PHI nodes here.
            {
                BlockRange().InsertAtEnd(LIR::Range(statement->GetTreeList(), statement->GetRootNode()));

                // If this statement has correct debug information, change it
                // into a debug info node and insert it into the LIR. Note that
                // we are currently reporting root info only back to the EE, so
                // if the leaf debug info is invalid we still attach it.
                // Note that we would like to have the invariant di.IsValid()
                // => parent.IsValid() but it is currently not the case for
                // NEWOBJ IL instructions where the debug info ends up attached
                // to the allocation instead of the constructor call.
                DebugInfo di = statement->GetDebugInfo();
                if (di.IsValid() || di.GetRoot().IsValid())
                {
                    GenTreeILOffset* ilOffset =
                        m_compiler->gtNewILOffsetNode(di DEBUGARG(statement->GetLastILOffset()));
                    BlockRange().InsertBefore(statement->GetTreeList(), ilOffset);
                }

                m_block = block;
                visitor.WalkTree(statement->GetRootNodePointer(), nullptr);
            }
        }

        block->SetFirstStmt(nullptr);
    }

    m_compiler->compRationalIRForm = true;

    if (mapParameters)
    {
        RewriteParameterUses();
    }

    return PhaseStatus::MODIFIED_EVERYTHING;
}

//------------------------------------------------------------------------
// ShouldRecordParameterUse:
//   Check whether a local node reads or kills a register-passed parameter we track.
//
// Arguments:
//   node - The node visited by rationalization.
//
// Returns:
//   True if the node should be recorded.
//
bool Rationalizer::ShouldRecordParameterUse(GenTree* node)
{
    assert(node->OperIs(GT_LCL_FLD, GT_STORE_LCL_VAR, GT_STORE_LCL_FLD, GT_LCL_ADDR));

    GenTreeLclVarCommon* lcl    = node->AsLclVarCommon();
    unsigned             lclNum = lcl->GetLclNum();
    if (lclNum >= m_compiler->info.compArgsCount)
    {
        return false;
    }

    LclVarDsc* param = m_compiler->lvaGetDesc(lclNum);
    if (param->lvPromoted || (!param->TypeIs(TYP_STRUCT) && !param->lvDoNotEnregister) ||
        !m_compiler->lvaGetParameterABIInfo(lclNum).HasAnyRegisterSegment())
    {
        return false;
    }

    if (node->OperIs(GT_LCL_FLD) && node->TypeIs(TYP_STRUCT))
    {
        return false;
    }

    return true;
}

//------------------------------------------------------------------------
// RecordParameterUse:
//   Save a read or kill of a register-passed parameter in execution order.
//
// Arguments:
//   node - The node visited by rationalization.
//
void Rationalizer::RecordParameterUse(GenTree* node)
{
    assert(m_parameterUses != nullptr);

    if (!ShouldRecordParameterUse(node))
    {
        return;
    }

    GenTreeLclVarCommon* lcl    = node->AsLclVarCommon();
    unsigned             lclNum = lcl->GetLclNum();
    ParameterUses*&      uses   = m_parameterUses[lclNum];
    if (uses == nullptr)
    {
        uses = new (m_compiler, CMK_ABI) ParameterUses(m_compiler->getAllocator(CMK_ABI));
    }

    uses->Uses.Push(ParameterUse{lcl, m_block});
    uses->HasKills |= !node->OperIs(GT_LCL_FLD);
    uses->HasReads |= node->OperIs(GT_LCL_FLD);
}

//------------------------------------------------------------------------
// ForgetParameterUses:
//   Invalidate recorded local uses before removing a discarded subtree.
//
// Arguments:
//   range - The discarded subtree.
//
void Rationalizer::ForgetParameterUses(const LIR::ReadOnlyRange& range)
{
    if (m_parameterUses == nullptr)
    {
        return;
    }

    for (GenTree* node : range)
    {
        if (!node->OperIs(GT_LCL_FLD, GT_LCL_ADDR) || !ShouldRecordParameterUse(node))
        {
            continue;
        }

        ParameterUses* uses = m_parameterUses[node->AsLclVarCommon()->GetLclNum()];
        assert(uses != nullptr);

        INDEBUG(bool found = false);
        for (ParameterUse& use : uses->Uses.TopDownOrder())
        {
            if (use.Node == node)
            {
                use.Node = nullptr;
                INDEBUG(found = true);
                break;
            }
        }
        assert(found);
    }
}

//------------------------------------------------------------------------
// RewriteParameterUses:
//   Replace field reads that must still observe the incoming parameter value.
//
void Rationalizer::RewriteParameterUses()
{
    BitVecTraits            traits(m_compiler->fgBBNumMax + 1, m_compiler);
    BitVec                  killedOnEntry = BitVecOps::UninitVal();
    bool                    haveKilledSet = false;
    ArrayStack<BasicBlock*> worklist(m_compiler->getAllocator(CMK_ABI));

    for (unsigned lclNum = 0; lclNum < m_compiler->info.compArgsCount; lclNum++)
    {
        ParameterUses* uses = m_parameterUses[lclNum];
        if ((uses == nullptr) || !uses->HasReads)
        {
            continue;
        }

        // If this parameter has any kills then compute the set of basic blocks
        // where the local was killed on entry.
        if (uses->HasKills)
        {
            if (!haveKilledSet)
            {
                killedOnEntry = BitVecOps::MakeEmpty(&traits);
                haveKilledSet = true;
            }
            else
            {
                BitVecOps::ClearD(&traits, killedOnEntry);
            }

            auto queueSuccessor = [&](BasicBlock* successor) {
                if (BitVecOps::TryAddElemD(&traits, killedOnEntry, successor->bbNum))
                {
                    worklist.Push(successor);
                }
                return BasicBlockVisit::Continue;
            };

            // A kill on any reaching path prevents using the incoming value. Include
            // exceptional flow and backedges, even backedges into a block containing a kill.
            BasicBlock* lastKillBlock = nullptr;
            for (const ParameterUse& use : uses->Uses.BottomUpOrder())
            {
                if ((use.Node != nullptr) && !use.Node->OperIs(GT_LCL_FLD) && (use.Block != lastKillBlock))
                {
                    use.Block->VisitAllSuccs(m_compiler, queueSuccessor);
                    lastKillBlock = use.Block;
                }
            }

            while (!worklist.Empty())
            {
                worklist.Pop()->VisitAllSuccs(m_compiler, queueSuccessor);
            }
        }

        BasicBlock* currentBlock = nullptr;
        bool        killed       = false;
        for (const ParameterUse& use : uses->Uses.BottomUpOrder())
        {
            if (use.Node == nullptr)
            {
                continue;
            }

            if (use.Block != currentBlock)
            {
                currentBlock = use.Block;
                // When starting a new block use the "killed" state we computed
                // by visiting blocks above
                killed = uses->HasKills && BitVecOps::IsMember(&traits, killedOnEntry, currentBlock->bbNum);
            }

            if (!use.Node->OperIs(GT_LCL_FLD))
            {
                // Once we see a kill consider all subsequent uses killed
                killed = true;
            }
            else if (!killed)
            {
                RewriteParameterField(currentBlock, use.Node->AsLclFld());
            }
        }
    }
}

//------------------------------------------------------------------------
// RewriteParameterField:
//   Extract a field from a local initialized with its incoming parameter register.
//
// Arguments:
//   block - Block containing the field read.
//   fld   - Field read proven to observe the incoming parameter value.
//
void Rationalizer::RewriteParameterField(BasicBlock* block, GenTreeLclFld* fld)
{
    m_compiler->compCurBB                    = block;
    const ABIPassingInformation& dataAbiInfo = m_compiler->lvaGetParameterABIInfo(fld->GetLclNum());
    const ABIPassingSegment*     regSegment  = nullptr;
    for (const ABIPassingSegment& segment : dataAbiInfo.Segments())
    {
        if (!segment.IsPassedInRegister())
        {
            continue;
        }

        assert(fld->GetLclOffs() <= m_compiler->lvaLclExactSize(fld->GetLclNum()));
        unsigned structAccessedSize =
            min(genTypeSize(fld), m_compiler->lvaLclExactSize(fld->GetLclNum()) - fld->GetLclOffs());
        if ((fld->GetLclOffs() < segment.Offset) ||
            (fld->GetLclOffs() + structAccessedSize > segment.Offset + segment.Size))
        {
            continue;
        }

        // TODO-CQ: Float -> !float extractions are not supported
        // TODO-CQ: Float -> float extractions with non-zero offset is not supported
        if (genIsValidFloatReg(segment.GetRegister()) &&
            (!varTypeUsesFloatReg(fld) || (fld->GetLclOffs() != segment.Offset)))
        {
            continue;
        }

        // Found a register segment this field is contained in
        regSegment = &segment;
        break;
    }

    if (regSegment == nullptr)
    {
        return;
    }

    JITDUMP("LCL_FLD use [%06u] in " FMT_BB " of parameter V%02u is contained in ", Compiler::dspTreeID(fld),
            block->bbNum, fld->GetLclNum());
    DBEXEC(VERBOSE, regSegment->Dump());
    JITDUMP("\n");

    // Find the final LIR use after all statements have been rationalized.
    LIR::Use use;
    if (!LIR::AsRange(block).TryGetUse(fld, &use))
    {
        JITDUMP("  ..but no use was found\n");
        return;
    }

    if (m_compiler->m_paramRegLocalMappings == nullptr)
    {
        m_compiler->m_paramRegLocalMappings =
            new (m_compiler, CMK_ABI) ArrayStack<ParameterRegisterLocalMapping>(m_compiler->getAllocator(CMK_ABI));
    }

    const ParameterRegisterLocalMapping* existingMapping =
        m_compiler->FindParameterRegisterLocalMappingByRegister(regSegment->GetRegister());

    unsigned remappedLclNum = BAD_VAR_NUM;
    if (existingMapping == nullptr)
    {
        LclVarDsc* param = m_compiler->lvaGetDesc(fld);
        if (!param->lvDoNotEnregister)
        {
            m_compiler->lvaSetVarDoNotEnregister(fld->GetLclNum() DEBUGARG(DoNotEnregisterReason::LocalField));
        }

        remappedLclNum = m_compiler->lvaGrabTemp(false DEBUGARG(
            m_compiler->printfAlloc("V%02u.%s", fld->GetLclNum(), getRegName(regSegment->GetRegister()))));

        // We always use the full width for integer registers even if the
        // width is shorter, because various places in the JIT will type
        // accesses larger to generate smaller code.

#ifdef TARGET_WASMARCH
        var_types fullWidthType = genActualType(regSegment->GetRegisterType());
#else
        var_types fullWidthType = TYP_I_IMPL;
#endif
        var_types registerType =
            genIsValidIntReg(regSegment->GetRegister()) ? fullWidthType : regSegment->GetRegisterType();
        if ((registerType == TYP_I_IMPL) && varTypeIsGC(fld))
        {
            registerType = fld->TypeGet();
        }

        LclVarDsc* varDsc = m_compiler->lvaGetDesc(remappedLclNum);
        varDsc->lvType    = genActualType(registerType);
        JITDUMP("Created new local V%02u for the mapping\n", remappedLclNum);

        m_compiler->m_paramRegLocalMappings->Emplace(regSegment, remappedLclNum, 0);
        varDsc->lvIsParamRegTarget = true;

        JITDUMP("New mapping: ");
        DBEXEC(VERBOSE, regSegment->Dump());
        JITDUMP(" -> V%02u\n", remappedLclNum);
    }
    else
    {
        remappedLclNum = existingMapping->LclNum;
    }

    GenTree* value = m_compiler->gtNewLclVarNode(remappedLclNum);

#ifdef TARGET_WASMARCH
    if (varTypeIsSIMD(value) && !varTypeIsSIMD(fld))
    {
        // Unlike native targets, wasm cannot reinterpret a v128 local access as a scalar.
        const unsigned laneOffset = fld->GetLclOffs() - regSegment->Offset;
        const unsigned scalarSize = genTypeSize(fld);
        assert((laneOffset % scalarSize) == 0);

        const unsigned laneIndex = laneOffset / scalarSize;
        value                    = m_compiler->gtNewSimdGetElementNode(fld->TypeGet(), value,
                                                                       m_compiler->gtNewIconNode(static_cast<ssize_t>(laneIndex)),
                                                                       fld->TypeGet(), genTypeSize(value));
    }
    else if (varTypeUsesFloatReg(value))
#else
    if (varTypeUsesFloatReg(value))
#endif // TARGET_WASMARCH
    {
        assert(fld->GetLclOffs() == regSegment->Offset);

        value->gtType = fld->TypeGet();

#ifdef FEATURE_SIMD
        // SIMD12s should be widened. We cannot do that with
        // WidenSIMD12IfNecessary as it does not expect to see SIMD12
        // accesses of SIMD16 locals here.
        if (value->TypeIs(TYP_SIMD12))
        {
            value->gtType = TYP_SIMD16;
        }
#endif
    }
    else
    {
        var_types registerType = value->TypeGet();

        if (fld->GetLclOffs() > regSegment->Offset)
        {
            assert(value->TypeIs(TYP_INT, TYP_LONG));
            GenTree* shiftAmount = m_compiler->gtNewIconNode((fld->GetLclOffs() - regSegment->Offset) * 8, TYP_INT);
            value = m_compiler->gtNewOperNode(varTypeIsSmall(fld) && varTypeIsSigned(fld) ? GT_RSH : GT_RSZ,
                                              value->TypeGet(), value, shiftAmount);
        }

        // Insert explicit normalization for small types (the LCL_FLD we
        // are replacing comes with this normalization). This is only required
        // if we didn't get the normalization via a right shift.
        if (varTypeIsSmall(fld) &&
            (fld->GetLclOffs() - regSegment->Offset + genTypeSize(fld) != genTypeSize(registerType)))
        {
            value = m_compiler->gtNewCastNode(TYP_INT, value, false, fld->TypeGet());
        }

        // If the node is still too large then get it to the right size
        if (genTypeSize(value) != genTypeSize(genActualType((fld))))
        {
            assert(genTypeSize(value) == 8);
            assert(genTypeSize(genActualType(fld)) == 4);

            if (value->OperIsScalarLocal())
            {
                // We can use lower bits directly
                value->gtType = TYP_INT;
            }
            else
            {
                value = m_compiler->gtNewCastNode(TYP_INT, value, false, TYP_INT);
            }
        }

        // Finally insert a bitcast if necessary
        if (value->TypeGet() != genActualType(fld))
        {
            value = m_compiler->gtNewBitCastNode(genActualType(fld), value);
        }
    }

    // Now replace the LCL_FLD.
    LIR::AsRange(block).InsertAfter(fld, LIR::SeqTree(m_compiler, value));
    use.ReplaceWith(value);
    JITDUMP("New user tree range:\n");
    DISPTREERANGE(LIR::AsRange(block), use.User());

    LIR::AsRange(block).Remove(fld);
}
