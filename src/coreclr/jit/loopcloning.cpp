// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

/*XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX
XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX
XX                                                                           XX
XX                            LoopCloning                                    XX
XX                                                                           XX
XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX
XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX
*/

#include "jitpch.h"
#include "jitstd/algorithm.h"

#ifdef DEBUG

//--------------------------------------------------------------------------------------------------
// ArrIndex::Print - debug print an ArrIndex struct in form: `V01[V02][V03]`.
//
// Arguments:
//      dim     (Optional) Print up to but not including this dimension. Default: print all dimensions.
//
void ArrIndex::Print(unsigned dim /* = -1 */)
{
    printf("V%02d", arrLcl);
    for (unsigned i = 0; i < ((dim == (unsigned)-1) ? rank : dim); ++i)
    {
        printf("[V%02d]", indLcls.Get(i));
    }
}

//--------------------------------------------------------------------------------------------------
// ArrIndex::PrintBoundsCheckNodes - debug print an ArrIndex struct bounds check node tree ids in
// form: `[000125][000113]`.
//
// Arguments:
//      dim     (Optional) Print up to but not including this dimension. Default: print all dimensions.
//
void ArrIndex::PrintBoundsCheckNodes(unsigned dim /* = -1 */)
{
    for (unsigned i = 0; i < ((dim == (unsigned)-1) ? rank : dim); ++i)
    {
        Compiler::printTreeID(bndsChks.Get(i));
    }
}

//--------------------------------------------------------------------------------------------------
// Print: debug print an SpanIndex struct in form: `V01[V02]`.
//
void SpanIndex::Print()
{
    printf("V%02d[V%02d]", lenLcl, indLcl);
}

//--------------------------------------------------------------------------------------------------
// PrintBoundsCheckNode: - debug print an SpanIndex struct bounds check node tree id
//
void SpanIndex::PrintBoundsCheckNode()
{
    Compiler::printTreeID(bndsChk);
}

#endif // DEBUG

//--------------------------------------------------------------------------------------------------
// ToGenTree - Convert an arrLen operation into a GenTree node.
//
// Arguments:
//      comp    Compiler instance to allocate trees
//      bb      Basic block of the new tree
//
// Return Values:
//      Returns the gen tree representation for arrLen or MD Array node as defined by
//      the "type" member
//
// Notes:
//      This tree produces a GT_IND(GT_INDEX_ADDR) node, the caller is supposed to morph it.
//
GenTree* LC_Array::ToGenTree(Compiler* comp, BasicBlock* bb)
{
    // If jagged array
    if (type == Jagged)
    {
        // Create a a[i][j][k].length type node.
        GenTree* arr  = comp->gtNewLclvNode(arrIndex->arrLcl, comp->lvaTable[arrIndex->arrLcl].lvType);
        int      rank = GetDimRank();
        for (int i = 0; i < rank; ++i)
        {
            GenTree* idx     = comp->gtNewLclvNode(arrIndex->indLcls[i], comp->lvaTable[arrIndex->indLcls[i]].lvType);
            GenTree* arrAddr = comp->gtNewArrayIndexAddr(arr, idx, TYP_REF, NO_CLASS_HANDLE);

            // Clear the range check flag and mark the index as non-faulting: we guarantee that all necessary range
            // checking has already been done by the time this array index expression is invoked.
            arrAddr->gtFlags &= ~GTF_INX_RNGCHK;
            arrAddr->gtFlags |= GTF_INX_ADDR_NONNULL;

            arr = comp->gtNewIndexIndir(arrAddr->AsIndexAddr());

            // We don't really need to call morph here if we import arr[i] directly
            // without gtNewArrayIndexAddr (but it's a bit of verbose).
            arr = comp->fgMorphTree(arr);
        }
        // If asked for arrlen invoke arr length operator.
        if (oper == ArrLen)
        {
            GenTree* arrLen = comp->gtNewArrLen(TYP_INT, arr, OFFSETOF__CORINFO_Array__length);

            // We already guaranteed (by a sequence of preceding checks) that the array length operator will not
            // throw an exception because we null checked the base array.
            // So, we should be able to do the following:
            //     arrLen->gtFlags &= ~GTF_EXCEPT;
            //     arrLen->gtFlags |= GTF_IND_NONFAULTING;
            // However, we then end up with a mix of non-faulting array length operators as well as normal faulting
            // array length operators in the slow-path of the cloned loops. CSE doesn't keep these separate, so bails
            // out on creating CSEs on this very useful type of CSE, leading to CQ losses in the cloned loop fast path.
            // TODO-CQ: fix this.
            return arrLen;
        }
        else
        {
            assert(oper == None);
            return arr;
        }
    }
    else
    {
        assert(type == MdArray);
        assert((oper == ArrLen) || (oper == LowerBound) || (oper == UpperBound));
        assert(mdRank > 0);
        assert((dim >= 0) && ((unsigned)dim < mdRank));
        GenTree* arr = comp->gtNewLclvNode(arrIndex->arrLcl, comp->lvaTable[arrIndex->arrLcl].lvType);

        if (oper == ArrLen)
        {
            return comp->gtNewMDArrLen(arr, (unsigned)dim, mdRank);
        }

        GenTree* lowerBound = comp->gtNewMDArrLowerBound(arr, (unsigned)dim, mdRank);
        if (oper == LowerBound)
        {
            return lowerBound;
        }

        // LowerBound + (Length - 1). The VM guarantees this does not overflow for non-empty
        // dimensions; for an empty dimension it may wrap, which only makes guards fail.
        GenTree* arr2   = comp->gtNewLclvNode(arrIndex->arrLcl, comp->lvaTable[arrIndex->arrLcl].lvType);
        GenTree* length = comp->gtNewMDArrLen(arr2, (unsigned)dim, mdRank);
        GenTree* lenM1  = comp->gtNewOperNode(GT_ADD, TYP_INT, length, comp->gtNewIconNode(-1));
        return comp->gtNewOperNode(GT_ADD, TYP_INT, lowerBound, lenM1);
    }
    return nullptr;
}

//--------------------------------------------------------------------------------------------------
// ToGenTree: Convert a Span.Length operation into a GenTree node.
//
// Arguments:
//     comp - Compiler instance to allocate trees
//
// Return Values:
//     Returns the gen tree representation for Span.Length
//
GenTree* LC_Span::ToGenTree(Compiler* comp)
{
    return comp->gtNewLclvNode(spanIndex->lenLcl, comp->lvaTable[spanIndex->lenLcl].lvType);
}

//--------------------------------------------------------------------------------------------------
// ToGenTree - Convert an "identifier" into a GenTree node.
//
// Arguments:
//      comp    Compiler instance to allocate trees
//      bb      Basic block of the new tree
//
// Return Values:
//      Returns the gen tree representation for either a constant or a variable or an arrLen operation
//      defined by the "type" member
//
GenTree* LC_Ident::ToGenTree(Compiler* comp, BasicBlock* bb)
{
    // Convert to GenTree nodes.
    switch (type)
    {
        case Const:
            assert(constant <= INT32_MAX);
            return comp->gtNewIconNode(constant);
        case Var:
        {
            GenTree* node = comp->gtNewLclvNode(lclNum, comp->lvaTable[lclNum].lvType);
            if (offset != 0)
            {
                node = comp->gtNewOperNode(GT_ADD, genActualType(node), node, comp->gtNewIconNode(offset));
            }
            return node;
        }
        case ArrAccess:
        {
            GenTree* node = arrAccess.ToGenTree(comp, bb);
            if (offset != 0)
            {
                node = comp->gtNewOperNode(GT_ADD, node->TypeGet(), node, comp->gtNewIconNode(offset));
            }
            return node;
        }
        case SpanAccess:
            return spanAccess.ToGenTree(comp);
        case Null:
            return comp->gtNewIconNode(0, lclType);
        case ClassHandle:
            return comp->gtNewIconHandleNode((size_t)clsHnd, GTF_ICON_CLASS_HDL);
        case IndirOfLocal:
        {
            GenTree* addr = comp->gtNewLclvNode(lclNum, comp->lvaTable[lclNum].lvType);
            if (indirOffs == 0)
            {
                return comp->gtNewMethodTableLookup(addr);
            }

            addr                 = comp->gtNewOperNode(GT_ADD, TYP_BYREF, addr,
                                                       comp->gtNewIconNode(static_cast<ssize_t>(indirOffs), TYP_I_IMPL));
            GenTree* const indir = comp->gtNewIndir(TYP_I_IMPL, addr, GTF_IND_INVARIANT);
            return indir;
        }
        case MethodAddr:
        {
            GenTreeIntCon* methodAddrHandle = comp->gtNewIconHandleNode((size_t)methAddr, GTF_ICON_FTN_ADDR);
            INDEBUG(methodAddrHandle->SetTargetHandle((size_t)targetMethHnd));
            return methodAddrHandle;
        }
        case IndirOfMethodAddrSlot:
        {
            GenTreeIntCon* slot = comp->gtNewIconHandleNode((size_t)methAddr, GTF_ICON_FTN_ADDR);
            INDEBUG(slot->SetTargetHandle((size_t)targetMethHnd));
            GenTree* indir = comp->gtNewIndir(TYP_I_IMPL, slot, GTF_IND_NONFAULTING | GTF_IND_INVARIANT);
            return indir;
        }
        default:
            assert(!"Could not convert LC_Ident to GenTree");
            unreached();
            break;
    }
}

//--------------------------------------------------------------------------------------------------
// ToGenTree - Convert an "expression" into a GenTree node.
//
// Arguments:
//      comp    Compiler instance to allocate trees
//      bb      Basic block of the new tree
//
// Return Values:
//      Returns the gen tree representation for either a constant or a variable or an arrLen operation
//      defined by the "type" member
//
GenTree* LC_Expr::ToGenTree(Compiler* comp, BasicBlock* bb)
{
    // Convert to GenTree nodes.
    switch (type)
    {
        case Ident:
            return ident.ToGenTree(comp, bb);
        default:
            assert(!"Could not convert LC_Expr to GenTree");
            unreached();
            break;
    }
}

//--------------------------------------------------------------------------------------------------
// ToGenTree - Convert a "condition" into a GenTree node.
//
// Arguments:
//      comp    Compiler instance to allocate trees
//      bb      Basic block of the new tree
//      invert  `true` if the condition should be inverted
//
// Return Values:
//      Returns the GenTree representation for the conditional operator on lhs and rhs trees
//
GenTree* LC_Condition::ToGenTree(Compiler* comp, BasicBlock* bb, bool invert)
{
    GenTree* op1Tree = op1.ToGenTree(comp, bb);
    GenTree* op2Tree = op2.ToGenTree(comp, bb);

    assert(genTypeSize(genActualType(op1Tree->TypeGet())) == genTypeSize(genActualType(op2Tree->TypeGet())));

    GenTree* result = comp->gtNewOperNode(invert ? GenTree::ReverseRelop(oper) : oper, TYP_INT, op1Tree, op2Tree);

    if (compareUnsigned)
    {
        result->SetUnsigned();
    }

    return result;
}

//--------------------------------------------------------------------------------------------------
// Evaluates - Evaluate a given loop cloning condition if it can be statically evaluated.
//
// Arguments:
//      pResult     OUT parameter. The evaluation result
//
// Return Values:
//      Returns true if the condition can be statically evaluated. If the condition's result
//      is statically unknown then return false. In other words, `*pResult` is valid only if the
//      function returns true.
//
bool LC_Condition::Evaluates(bool* pResult)
{
    // "arr.Length + k1 RELOP arr.Length + k2" can be decided from k1 and k2 alone, since
    // array lengths are in [0, Array.MaxLength] and so neither side can overflow for the
    // offsets checked below.
    if ((op1.type == LC_Expr::Ident) && (op2.type == LC_Expr::Ident) && (op1.ident.type == LC_Ident::ArrAccess) &&
        (op2.ident.type == LC_Ident::ArrAccess) && !compareUnsigned && (op1.ident.offset != op2.ident.offset))
    {
        const LC_Array& arr1      = op1.ident.GetArrAccess();
        const LC_Array& arr2      = op2.ident.GetArrAccess();
        const int       maxOffset = INT32_MAX - static_cast<int>(CORINFO_Array_MaxLength);
        if ((arr1.oper == LC_Array::ArrLen) && (arr1 == arr2) && (op1.ident.offset <= maxOffset) &&
            (op2.ident.offset <= maxOffset))
        {
            const int k1 = op1.ident.offset;
            const int k2 = op2.ident.offset;
            switch (oper)
            {
                case GT_EQ:
                case GT_NE:
                    *pResult = (oper == GT_NE);
                    return true;
                case GT_LT:
                    *pResult = k1 < k2;
                    return true;
                case GT_LE:
                    *pResult = k1 <= k2;
                    return true;
                case GT_GT:
                    *pResult = k1 > k2;
                    return true;
                case GT_GE:
                    *pResult = k1 >= k2;
                    return true;
                default:
                    break;
            }
        }
    }

    switch (oper)
    {
        case GT_EQ:
        case GT_GE:
        case GT_LE:
            // If op1 == op2 then equality should result in true.
            if (op1 == op2)
            {
                *pResult = true;
                return true;
            }
            break;

        case GT_GT:
        case GT_LT:
        case GT_NE:
            // If op1 == op2 then inequality should result in false.
            if (op1 == op2)
            {
                *pResult = false;
                return true;
            }
            break;

        default:
            // for all other 'oper' kinds, we will return false
            break;
    }
    return false;
}

//--------------------------------------------------------------------------------------------------
// Combines - Check whether two conditions would combine to yield a single new condition.
//
// Arguments:
//      cond        The condition that is checked if it would combine with "*this" condition.
//      newCond     The resulting combined condition.
//
// Return Values:
//      Returns true if "cond" combines with the "this" condition.
//      "newCond" contains the combines condition.
//
// Operation:
//      Check if both conditions are equal. If so, return just 1 of them.
//      Swap the operands and relational operator to check for equivalent conditions.
//
// Notes:
//      This is not a full-fledged expression optimizer, it is supposed
//      to remove redundant conditions that are generated for optimization
//      opportunities. Anything further should be implemented as needed.
//      For example, for (i = beg; i < end; i += inc) a[i]. Then, the conditions
//      would be: "beg >= 0, end <= a.len, inc > 0"
bool LC_Condition::Combines(const LC_Condition& cond, LC_Condition* newCond)
{
    if (GenTree::StaticOperIs(oper, GT_LT, GT_LE, GT_GT, GT_GE) && (compareUnsigned != cond.compareUnsigned))
    {
        return false;
    }

    if ((oper == cond.oper) && (op1 == cond.op1) && (op2 == cond.op2))
    {
        *newCond = *this;
        return true;
    }
    else if (GenTree::StaticOperIs(oper, GT_LT, GT_LE, GT_GT, GT_GE) && (GenTree::SwapRelop(oper) == cond.oper) &&
             (op1 == cond.op2) && (op2 == cond.op1))
    {
        *newCond = *this;
        return true;
    }
    return false;
}

//--------------------------------------------------------------------------------------------------
// GetLoopOptInfo - Retrieve the loop opt info candidate array.
//
// Arguments:
//      loopNum     the loop index.
//
// Return Values:
//      Return the optInfo array member. The method doesn't allocate memory.
//
JitExpandArrayStack<LcOptInfo*>* LoopCloneContext::GetLoopOptInfo(unsigned loopNum)
{
    return optInfo[loopNum];
}

//--------------------------------------------------------------------------------------------------
// CancelLoopOptInfo - Cancel loop cloning optimization for this loop.
//
// Arguments:
//      loopNum     the loop index.
//
// Return Values:
//      None.
//
void LoopCloneContext::CancelLoopOptInfo(unsigned loopNum)
{
    JITDUMP("Cancelling loop cloning for loop " FMT_LP "\n", loopNum);
    optInfo[loopNum] = nullptr;
    if (conditions[loopNum] != nullptr)
    {
        conditions[loopNum]->Reset();
        conditions[loopNum] = nullptr;
    }
}

//--------------------------------------------------------------------------------------------------
// EnsureLoopOptInfo - Retrieve the loop opt info candidate array, if it is not present, allocate
//      memory.
//
// Arguments:
//      loopNum     the loop index.
//
// Return Values:
//      The array of optimization candidates for the loop.
//
JitExpandArrayStack<LcOptInfo*>* LoopCloneContext::EnsureLoopOptInfo(unsigned loopNum)
{
    if (optInfo[loopNum] == nullptr)
    {
        optInfo[loopNum] = new (alloc) JitExpandArrayStack<LcOptInfo*>(alloc, 4);
    }
    return optInfo[loopNum];
}

//--------------------------------------------------------------------------------------------------
// EnsureLoopOptInfo - Retrieve the loop cloning conditions candidate array,
//      if it is not present, allocate memory.
//
// Arguments:
//      loopNum     the loop index.
//
// Return Values:
//      The array of cloning conditions for the loop.
//
JitExpandArrayStack<LC_Condition>* LoopCloneContext::EnsureConditions(unsigned loopNum)
{
    if (conditions[loopNum] == nullptr)
    {
        conditions[loopNum] = new (alloc) JitExpandArrayStack<LC_Condition>(alloc, 4);
    }
    return conditions[loopNum];
}

//--------------------------------------------------------------------------------------------------
// GetConditions - Get the cloning conditions array for the loop, no allocation.
//
// Arguments:
//      loopNum     the loop index.
//
// Return Values:
//      The array of cloning conditions for the loop.
//
JitExpandArrayStack<LC_Condition>* LoopCloneContext::GetConditions(unsigned loopNum)
{
    return conditions[loopNum];
}

//--------------------------------------------------------------------------------------------------
// EnsureArrayDerefs - Ensure an array of array dereferences is created if it doesn't exist.
//
// Arguments:
//      loopNum     the loop index.
//
// Return Values:
//      The array of array dereferences for the loop.
//
JitExpandArrayStack<LC_Array>* LoopCloneContext::EnsureArrayDerefs(unsigned loopNum)
{
    if (arrayDerefs[loopNum] == nullptr)
    {
        arrayDerefs[loopNum] = new (alloc) JitExpandArrayStack<LC_Array>(alloc, 4);
    }
    return arrayDerefs[loopNum];
}

//--------------------------------------------------------------------------------------------------
// EnsureObjDerefs - Ensure an array of object dereferences is created if it doesn't exist.
//
// Arguments:
//      loopNum     the loop index.
//
// Return Values:
//      The array of object dereferences for the loop.
//
JitExpandArrayStack<LC_Ident>* LoopCloneContext::EnsureObjDerefs(unsigned loopNum)
{
    if (objDerefs[loopNum] == nullptr)
    {
        objDerefs[loopNum] = new (alloc) JitExpandArrayStack<LC_Ident>(alloc, 4);
    }
    return objDerefs[loopNum];
}

//--------------------------------------------------------------------------------------------------
// HasBlockConditions - Check if there are block level conditions for the loop.
//
// Arguments:
//      loopNum     the loop index.
//
// Return Values:
//      Return true if there are any block level conditions.
//
bool LoopCloneContext::HasBlockConditions(unsigned loopNum)
{
    JitExpandArrayStack<JitExpandArrayStack<LC_Condition>*>* levelCond = blockConditions[loopNum];
    if (levelCond == nullptr)
    {
        return false;
    }

    // Walk through each block to check if any of them has conditions.
    for (unsigned i = 0; i < levelCond->Size(); ++i)
    {
        if ((*levelCond)[i]->Size() > 0)
        {
            return true;
        }
    }
    return false;
}

//--------------------------------------------------------------------------------------------------
// GetBlockConditions - Return block level conditions for the loop.
//
// Arguments:
//      loopNum     the loop index.
//
// Return Values:
//      Return block conditions.
//
JitExpandArrayStack<JitExpandArrayStack<LC_Condition>*>* LoopCloneContext::GetBlockConditions(unsigned loopNum)
{
    assert(HasBlockConditions(loopNum));
    return blockConditions[loopNum];
}

//--------------------------------------------------------------------------------------------------
// EnsureBlockConditions - Allocate block level conditions for the loop if not exists.
//
// Arguments:
//      loopNum     the loop index.
//      condBlocks  the number of block-level conditions for each loop, corresponding to the blocks
//                  created.
//
// Return Values:
//      Return block conditions.
//
JitExpandArrayStack<JitExpandArrayStack<LC_Condition>*>* LoopCloneContext::EnsureBlockConditions(unsigned loopNum,
                                                                                                 unsigned condBlocks)
{
    if (blockConditions[loopNum] == nullptr)
    {
        blockConditions[loopNum] = new (alloc) JitExpandArrayStack<JitExpandArrayStack<LC_Condition>*>(alloc);
    }

    JitExpandArrayStack<JitExpandArrayStack<LC_Condition>*>* levelCond = blockConditions[loopNum];
    // Iterate backwards to make sure the expand array stack reallocs just once here.
    unsigned prevSize = levelCond->Size();
    for (unsigned i = condBlocks; i > prevSize; i--)
    {
        levelCond->Set(i - 1, new (alloc) JitExpandArrayStack<LC_Condition>(alloc));
    }

    return levelCond;
}

#ifdef DEBUG
void LoopCloneContext::PrintBlockConditions(unsigned loopNum)
{
    printf("Block conditions:\n");

    JitExpandArrayStack<JitExpandArrayStack<LC_Condition>*>* blockConds = blockConditions[loopNum];
    if (blockConds == nullptr || blockConds->Size() == 0)
    {
        printf("No block conditions\n");
        return;
    }

    for (unsigned i = 0; i < blockConds->Size(); ++i)
    {
        PrintBlockLevelConditions(i, (*blockConds)[i]);
    }
}
void LoopCloneContext::PrintBlockLevelConditions(unsigned level, JitExpandArrayStack<LC_Condition>* levelCond)
{
    printf("%d = ", level);
    for (unsigned j = 0; j < levelCond->Size(); ++j)
    {
        if (j != 0)
        {
            printf(" && ");
        }
        printf("(");
        (*levelCond)[j].Print();
        printf(")");
    }
    printf("\n");
}
#endif

//--------------------------------------------------------------------------------------------------
// EvaluateConditions - Evaluate the loop cloning conditions statically, if they can be evaluated.
//
// Arguments:
//      loopNum     the loop index.
//      pAllTrue    OUT parameter. `*pAllTrue` is set to `true` if all the cloning conditions statically
//                  evaluate to true.
//      pAnyFalse   OUT parameter. `*pAnyFalse` is set to `true` if some cloning condition statically
//                  evaluate to false.
//      verbose     verbose logging required.
//
// Return Values:
//      None.
//
// Operation:
//      For example, a condition like "V02 >= V02" statically evaluates to true. Caller should detect such
//      conditions and remove them from the "conditions" array.
//
//      Similarly, conditions like "V02 > V02" will evaluate to "false". In this case caller has to abort
//      loop cloning optimization for the loop. Note that the assumption for conditions is that they will
//      all be "AND"ed, so statically we know we will never take the fast path.
//
//      Sometimes we simply can't say statically whether "V02 > V01.length" is true or false.
//      In that case, `*pAllTrue` will be false because this condition doesn't evaluate to "true" and
//      `*pAnyFalse` could be false if no other condition statically evaluates to "false".
//
//      If `*pAnyFalse` is true, we set that and return, and `*pAllTrue` is not accurate, since the loop cloning
//      needs to be aborted.
//
void LoopCloneContext::EvaluateConditions(unsigned loopNum, bool* pAllTrue, bool* pAnyFalse DEBUGARG(bool verbose))
{
    bool allTrue  = true;
    bool anyFalse = false;

    JitExpandArrayStack<LC_Condition>& conds = *conditions[loopNum];

    JITDUMP("Evaluating %d loop cloning conditions for loop " FMT_LP "\n", conds.Size(), loopNum);

    assert(conds.Size() > 0);
    for (unsigned i = 0; i < conds.Size(); ++i)
    {
#ifdef DEBUG
        if (verbose)
        {
            printf("Considering condition %d: (", i);
            conds[i].Print();
        }
#endif

        bool res = false;
        // Check if this condition evaluates to true or false.
        if (conds[i].Evaluates(&res))
        {
            JITDUMP(") evaluates to %s\n", dspBool(res));
            if (!res)
            {
                anyFalse = true;

                // Since this will force us to abort loop cloning, there is no need compute an accurate `allTrue`,
                // so we can break out of the loop now.
                break;
            }
        }
        else
        {
            JITDUMP("), could not be evaluated\n");
            allTrue = false;
        }
    }

    JITDUMP("Evaluation result allTrue = %s, anyFalse = %s\n", dspBool(allTrue), dspBool(anyFalse));
    *pAllTrue  = allTrue;
    *pAnyFalse = anyFalse;
}

//--------------------------------------------------------------------------------------------------
// OptimizeConditions - Evaluate the loop cloning conditions statically, if they can be evaluated
//      then optimize the "conditions" array accordingly.
//
// Arguments:
//      conds   The conditions array to optimize.
//
// Return Values:
//      None.
//
// Operation:
//      For example, a condition like "V02 >= V02" statically evaluates to true. Remove such conditions
//      from the "conditions" array.
//
//      Similarly, conditions like "V02 > V02" will evaluate to "false". In this case abort loop cloning
//      optimization for the loop.
//
//      Sometimes, two conditions will combine together to yield a single condition, then remove a
//      duplicate condition.
void LoopCloneContext::OptimizeConditions(JitExpandArrayStack<LC_Condition>& conds)
{
    for (unsigned i = 0; i < conds.Size(); ++i)
    {
        // Check if the conditions evaluate.
        bool result = false;
        if (conds[i].Evaluates(&result))
        {
            // If statically known to be true, then remove this condition.
            if (result)
            {
                conds.Remove(i);
                --i;
                continue;
            }
            else
            {
                // Some condition is statically false, then simply indicate
                // not to clone this loop.
                CancelLoopOptInfo(i);
                break;
            }
        }

        // Check for all other conditions[j], if it would combine with
        // conditions[i].
        for (unsigned j = i + 1; j < conds.Size(); ++j)
        {
            LC_Condition newCond;
            if (conds[i].Combines(conds[j], &newCond))
            {
                conds.Remove(j);
                conds[i] = newCond;
                i        = -1;
                break;
            }
        }
    }
#ifdef DEBUG
    // Make sure we didn't miss some combining.
    for (unsigned i = 0; i < conds.Size(); ++i)
    {
        for (unsigned j = 0; j < conds.Size(); ++j)
        {
            LC_Condition newCond;
            if ((i != j) && conds[i].Combines(conds[j], &newCond))
            {
                assert(!"Loop cloning conditions can still be optimized further.");
            }
        }
    }
#endif
}

//--------------------------------------------------------------------------------------------------
// OptimizeBlockConditions - Optimize block level conditions.
//
// Arguments:
//      loopNum     the loop index.
//
// Operation:
//       Calls OptimizeConditions helper on block level conditions.
//
// Return Values:
//      None.
//
void LoopCloneContext::OptimizeBlockConditions(unsigned loopNum DEBUGARG(bool verbose))
{
    if (!HasBlockConditions(loopNum))
    {
        return;
    }
    JitExpandArrayStack<JitExpandArrayStack<LC_Condition>*>* levelCond = blockConditions[loopNum];
    for (unsigned i = 0; i < levelCond->Size(); ++i)
    {
        OptimizeConditions(*((*levelCond)[i]));
    }
#ifdef DEBUG
    if (verbose)
    {
        printf("After optimizing block-level cloning conditions\n\t");
        PrintConditions(loopNum);
        printf("\n");
    }
#endif
}

//--------------------------------------------------------------------------------------------------
// OptimizeConditions - Optimize cloning conditions.
//
// Arguments:
//      loopNum     the loop index.
//      verbose     verbose logging required.
//
// Operation:
//       Calls OptimizeConditions helper on cloning conditions.
//
// Return Values:
//      None.
//
void LoopCloneContext::OptimizeConditions(unsigned loopNum DEBUGARG(bool verbose))
{
#ifdef DEBUG
    if (verbose)
    {
        printf("Before optimizing cloning conditions\n\t");
        PrintConditions(loopNum);
        printf("\n");
    }
#endif
    JitExpandArrayStack<LC_Condition>& conds = *conditions[loopNum];
    OptimizeConditions(conds);

#ifdef DEBUG
    if (verbose)
    {
        printf("After optimizing cloning conditions\n\t");
        PrintConditions(loopNum);
        printf("\n");
    }
#endif
}

#ifdef DEBUG
//--------------------------------------------------------------------------------------------------
// PrintConditions - Print loop cloning conditions necessary to clone the loop.
//
// Arguments:
//      loopNum     the loop index.
//
// Return Values:
//      None.
//
void LoopCloneContext::PrintConditions(unsigned loopNum)
{
    if (conditions[loopNum] == nullptr)
    {
        printf("NO conditions");
        return;
    }
    if (conditions[loopNum]->Size() == 0)
    {
        printf("Conditions were optimized away! Will always take cloned path.");
        return;
    }
    for (unsigned i = 0; i < conditions[loopNum]->Size(); ++i)
    {
        if (i != 0)
        {
            printf(" && ");
        }
        printf("(");
        (*conditions[loopNum])[i].Print();
        printf(")");
    }
}
#endif

//--------------------------------------------------------------------------------------------------
// GetLoopIterInfo: Get the analyzed loop iteration for a loop.
//
// Arguments:
//   loopNum - Index of loop, as returned by FlowGraphNaturalLoop::GetIndex().
//
// Returns:
//   The info, or nullptr if the loop iteration structure could not be
//   analyzed.
//
NaturalLoopIterInfo* LoopCloneContext::GetLoopIterInfo(unsigned loopNum)
{
    return iterInfo[loopNum];
}

//--------------------------------------------------------------------------------------------------
// SetLoopIterInfo: Set the analyzed loop iteration for a loop.
//
// Arguments:
//   loopNum - Index of loop, as returned by FlowGraphNaturalLoop::GetIndex().
//   info    - Info to store
//
void LoopCloneContext::SetLoopIterInfo(unsigned loopNum, NaturalLoopIterInfo* info)
{
    iterInfo[loopNum] = info;
}

//--------------------------------------------------------------------------------------------------
// CondToStmtInBlock: Convert an array of conditions to IR. Evaluate them into a JTRUE stmt and add it to
// a new block after `insertAfter`.
//
// Arguments:
//      comp          - Compiler instance
//      conds         - Array of conditions to evaluate into a JTRUE stmt
//      slowPreheader - Branch here on condition failure
//      insertAfter   - Insert the conditions in a block after this block
//
// Notes:
//      If any condition fails, branch to the `slowPreheader` block. There are two options here:
//      1. Generate all the conditions in a single block using bitwise `&` to merge them, e.g.:
//            jmpTrue(cond1 & cond2 ... == 0) => slowPreheader
//         In this form, we always execute all the conditions (there is no short-circuit evaluation).
//         Since we expect that in the usual case all the conditions will fail, and we'll execute the
//         loop fast path, the lack of short-circuit evaluation is not a problem. If the code is smaller
//         and faster, this would be preferable.
//      2. Generate each condition in a separate block, e.g.:
//            jmpTrue(!cond1) => slowPreheader
//            jmpTrue(!cond2) => slowPreheader
//            ...
//         If this code is smaller/faster, this can be preferable. Also, the flow graph is more normal,
//         and amenable to downstream flow optimizations.
//
//      Which option we choose is currently compile-time determined.
//
//      We assume that `insertAfter` is in the same loop (we can clone its loop
//      number). If `insertAfter` is a fallthrough block then a predecessor
//      link is added.
//
// Return Value:
//      Last block added
//
BasicBlock* LoopCloneContext::CondToStmtInBlock(Compiler*                          comp,
                                                JitExpandArrayStack<LC_Condition>& conds,
                                                BasicBlock*                        slowPreheader,
                                                BasicBlock*                        insertAfter,
                                                unsigned                           totalCondsInChain)
{
    noway_assert(conds.Size() > 0);
    assert(slowPreheader != nullptr);
    assert(totalCondsInChain >= conds.Size());

    // For now assume high likelihood for the fast path,
    // uniformly spread across the gating branches.
    //
    // For "normal" cloning this is probably ok. For GDV cloning this
    // may be inaccurate. We should key off the type test likelihood(s).
    //
    // `totalCondsInChain` counts cond blocks across all calls for one cloning op,
    // so the chain's cumulative fast-path probability is fastPathWeightScaleFactor.
    //
    const weight_t fastLikelihood = fastPathWeightScaleFactor;

    // totalCondsInChain branches must all be true to execute the fast loop.
    // Use the N'th root.
    //
    const weight_t fastLikelihoodPerBlock = exp(log(fastLikelihood) / (weight_t)totalCondsInChain);

    for (unsigned i = 0; i < conds.Size(); ++i)
    {
        BasicBlock* newBlk = comp->fgNewBBafter(BBJ_COND, insertAfter, /*extendRegion*/ true);
        newBlk->inheritWeight(insertAfter);

        JITDUMP("Adding " FMT_BB " -> " FMT_BB "\n", newBlk->bbNum, slowPreheader->bbNum);
        FlowEdge* const trueEdge = comp->fgAddRefPred(slowPreheader, newBlk);
        newBlk->SetTrueEdge(trueEdge);
        trueEdge->setLikelihood(1 - fastLikelihoodPerBlock);

        if (insertAfter->KindIs(BBJ_COND))
        {
            JITDUMP("Adding " FMT_BB " -> " FMT_BB "\n", insertAfter->bbNum, newBlk->bbNum);
            FlowEdge* const falseEdge = comp->fgAddRefPred(newBlk, insertAfter);
            insertAfter->SetFalseEdge(falseEdge);
            falseEdge->setLikelihood(fastLikelihoodPerBlock);
        }

        JITDUMP("Adding conditions %u to " FMT_BB "\n", i, newBlk->bbNum);

        GenTree* cond = conds[i].ToGenTree(comp, newBlk, /* invert */ true);
        cond->gtFlags |= (GTF_RELOP_JMP_USED | GTF_DONT_CSE);
        GenTree*   jmpTrueTree = comp->gtNewOperNode(GT_JTRUE, TYP_VOID, cond);
        Statement* stmt        = comp->fgNewStmtFromTree(jmpTrueTree);

        comp->fgInsertStmtAtEnd(newBlk, stmt);
        insertAfter = newBlk;
    }

    return insertAfter;
}

//--------------------------------------------------------------------------------------------------
// Lcl - the current node's local variable.
//
// Arguments:
//      None.
//
// Operation:
//      If level is 0, then just return the array base. Else return the index variable on dim 'level'
//
// Return Values:
//      The local variable in the node's level.
//
unsigned LC_ArrayDeref::Lcl()
{
    unsigned lvl = level;
    if (lvl == 0)
    {
        return array.arrIndex->arrLcl;
    }
    lvl--;
    return array.arrIndex->indLcls[lvl];
}

//--------------------------------------------------------------------------------------------------
// HasChildren - Check if there are children to 'this' node.
//
// Arguments:
//      None.
//
// Return Values:
//      Return true if children are present.
//
bool LC_ArrayDeref::HasChildren()
{
    return children != nullptr && children->Size() > 0;
}

//--------------------------------------------------------------------------------------------------
// DeriveLevelConditions - Generate conditions for each level of the tree.
//
// Arguments:
//      conds       An array of conditions for each level i.e., (level x conditions). This array will
//                  contain the conditions for the tree at the end of the method.
//
// Operation:
//      level0 yields only (a != null) condition. All other levels yield two conditions:
//      (level < a[...].length && a[...][level] != null)
//
// Return Values:
//      None
//
void LC_ArrayDeref::DeriveLevelConditions(JitExpandArrayStack<JitExpandArrayStack<LC_Condition>*>* conds)
{
    if (level == 0)
    {
        // For level 0, just push (a != null).
        (*conds)[level]->Push(LC_Condition(GT_NE, LC_Expr(LC_Ident::CreateVar(Lcl(), array.arrIndex->arrType)),
                                           LC_Expr(LC_Ident::CreateNull(array.arrIndex->arrType))));
    }
    else
    {
        // Adjust for level0 having just 1 condition and push conditions (i >= 0) && (i < a.len).
        // We fold the two compares into one using unsigned compare, since we know a.len is non-negative.
        //
        LC_Array arrLen = array;
        arrLen.oper     = LC_Array::ArrLen;
        arrLen.dim      = level - 1;
        (*conds)[level * 2 - 1]->Push(LC_Condition(GT_LT, LC_Expr(LC_Ident::CreateVar(Lcl(), TYP_INT)),
                                                   LC_Expr(LC_Ident::CreateArrAccess(arrLen)), /*unsigned*/ true));

        // Push condition (a[i] != null)
        LC_Array arrTmp = array;
        arrTmp.dim      = level;
        (*conds)[level * 2]->Push(
            LC_Condition(GT_NE, LC_Expr(LC_Ident::CreateArrAccess(arrTmp)), LC_Expr(LC_Ident::CreateNull())));
    }

    // Invoke on the children recursively.
    if (HasChildren())
    {
        for (unsigned i = 0; i < children->Size(); ++i)
        {
            (*children)[i]->DeriveLevelConditions(conds);
        }
    }
}

//--------------------------------------------------------------------------------------------------
// EnsureChildren - Create an array of child nodes if nullptr.
//
// Arguments:
//      alloc   CompAllocator instance
//
// Return Values:
//      None
//
void LC_ArrayDeref::EnsureChildren(CompAllocator alloc)
{
    if (children == nullptr)
    {
        children = new (alloc) JitExpandArrayStack<LC_ArrayDeref*>(alloc);
    }
}

//--------------------------------------------------------------------------------------------------
// Find - Find the node representing the local variable in child nodes of the 'this' node.
//
// Arguments:
//      lcl     the local to find in the children array
//
// Return Values:
//      The child node if found or nullptr.
//
LC_ArrayDeref* LC_ArrayDeref::Find(unsigned lcl)
{
    return Find(children, lcl);
}

//--------------------------------------------------------------------------------------------------
// Find - Find the node representing the local variable in a list of nodes.
//
// Arguments:
//      lcl          the local to find.
//      children     the list of nodes to find the node representing the lcl.
//
// Return Values:
//      The node if found or nullptr.
//

// static
LC_ArrayDeref* LC_ArrayDeref::Find(JitExpandArrayStack<LC_ArrayDeref*>* children, unsigned lcl)
{
    if (children == nullptr)
    {
        return nullptr;
    }
    for (unsigned i = 0; i < children->Size(); ++i)
    {
        if ((*children)[i]->Lcl() == lcl)
        {
            return (*children)[i];
        }
    }
    return nullptr;
}

//------------------------------------------------------------------------
// CreateMdArrayIdent: Create a loop cloning identifier for a per-dimension
// property (length, lower bound, or upper bound) of an MD array local.
//
// Arguments:
//     comp   - compiler instance
//     arrLcl - the MD array local
//     dim    - dimension
//     rank   - array rank
//     oper   - which property to read
//     offset - constant added to the property value
//
// Return Value:
//     The identifier.
//
static LC_Ident CreateMdArrayIdent(
    Compiler* comp, unsigned arrLcl, unsigned dim, unsigned rank, LC_Array::OperType oper, int offset = 0)
{
    ArrIndex* index = new (comp, CMK_LoopClone) ArrIndex(comp->getAllocator(CMK_LoopClone));
    index->arrLcl   = arrLcl;
    index->arrType  = TYP_REF;
    index->rank     = rank;

    LC_Array arr(LC_Array::MdArray, index, (int)dim, oper);
    arr.mdRank = rank;
    return LC_Ident::CreateArrAccess(arr, offset);
}

//------------------------------------------------------------------------
// optDeriveLoopCloningConditions: Derive loop cloning conditions.
//
// Arguments:
//     loop    -  the current loop for which conditions are derived.
//     context -  data structure where all loop cloning info is kept.
//
// Return Value:
//     "false" if conditions cannot be obtained. "true" otherwise.
//     The cloning conditions are updated in the "conditions"[loopNum] field
//     of the "context" parameter.
//
// Operation:
//     Inspect the loop cloning optimization candidates and populate the conditions necessary
//     for each optimization candidate. Checks if the loop stride is "> 0" if the loop
//     condition is `<` or `<=`. If the initializer is "var" init then adds condition
//     "var >= 0", and if the loop is var limit then, "var >= 0" and "var <= a.len"
//     are added to "context". These conditions are checked in the pre-header block
//     and the cloning choice is made.
//
// Assumption:
//      Callers should assume AND operation is used i.e., if all conditions are
//      true, then take the fast path.
//
bool Compiler::optDeriveLoopCloningConditions(FlowGraphNaturalLoop* loop, LoopCloneContext* context)
{
    JITDUMP("------------------------------------------------------------\n");
    JITDUMP("Deriving cloning conditions for " FMT_LP "\n", loop->GetIndex());

    JitExpandArrayStack<LcOptInfo*>* optInfos = context->GetLoopOptInfo(loop->GetIndex());
    assert(optInfos->Size() > 0);

    // If we have spans, that means we have to be careful about the stride (see below).
    //
    bool hasSpans = false;

    // We only need to check for iteration behavior if we have array checks.
    //
    bool checkIterationBehavior = false;

    for (unsigned i = 0; i < optInfos->Size(); ++i)
    {
        LcOptInfo* const optInfo = optInfos->Get(i);
        switch (optInfo->GetOptType())
        {
            case LcOptInfo::LcJaggedArray:
            case LcOptInfo::LcMdArray:
                checkIterationBehavior = true;
                break;

            case LcOptInfo::LcSpan:
                checkIterationBehavior = true;
                hasSpans               = true;
                break;

            case LcOptInfo::LcTypeTest:
            {
                LcTypeTestOptInfo* ttInfo = optInfo->AsLcTypeTestOptInfo();
                LC_Ident           objDeref =
                    LC_Ident::CreateIndirOfLocal(ttInfo->lclNum, 0, ttInfo->methodTableIndir->Addr()->TypeGet());
                LC_Ident     methodTable = LC_Ident::CreateClassHandle(ttInfo->clsHnd);
                LC_Condition cond(GT_EQ, LC_Expr(objDeref), LC_Expr(methodTable));
                context->EnsureObjDerefs(loop->GetIndex())->Push(objDeref);
                context->EnsureConditions(loop->GetIndex())->Push(cond);
                break;
            }

            case LcOptInfo::LcMethodAddrTest:
            {
                LcMethodAddrTestOptInfo* test = optInfo->AsLcMethodAddrTestOptInfo();
                LC_Ident                 objDeref =
                    LC_Ident::CreateIndirOfLocal(test->delegateLclNum, eeGetEEInfo()->offsetOfDelegateFirstTarget,
                                                 test->delegateAddressIndir->Addr()->TypeGet());
                LC_Ident methAddr;
                if (test->isSlot)
                {
                    methAddr = LC_Ident::CreateIndirMethodAddrSlot(test->methAddr DEBUG_ARG(test->targetMethHnd));
                }
                else
                {
                    methAddr = LC_Ident::CreateMethodAddr(test->methAddr DEBUG_ARG(test->targetMethHnd));
                }

                LC_Condition cond(GT_EQ, LC_Expr(objDeref), LC_Expr(methAddr));

                context->EnsureObjDerefs(loop->GetIndex())->Push(objDeref);
                context->EnsureConditions(loop->GetIndex())->Push(cond);
                break;
            }

            default:
                assert(!"Unknown opt type");
                return false;
        }
    }

    if (!checkIterationBehavior)
    {
        // No array conditions here, so we're done
        //
        JITDUMP("Conditions: ");
        DBEXEC(verbose, context->PrintConditions(loop->GetIndex()));
        JITDUMP("\n");
        return true;
    }

    NaturalLoopIterInfo* iterInfo = context->GetLoopIterInfo(loop->GetIndex());
    // Loop tests we can reason about for cloning: ordered relops (LT/LE/GT/GE) and
    // NE limits (treated as LT/GT-equivalent when stride is exactly +/-1; see
    // NaturalLoopIterInfo::IsIncreasingLoop/IsDecreasingLoop).
    //
    if (!GenTree::StaticOperIs(iterInfo->TestOper(), GT_LT, GT_LE, GT_GT, GT_GE, GT_NE))
    {
        // We can't reason about how this loop iterates
        return false;
    }

    const bool isIncreasingLoop = iterInfo->IsIncreasingLoop();
    if (!isIncreasingLoop && !iterInfo->IsDecreasingLoop())
    {
        // Normally, we reject weird-looking loops in optIsLoopClonable, but it's not the case
        // when we have both GDVs and array checks inside such loops.
        return false;
    }

    if (iterInfo->HasMDArrayBoundedRangeLoop && !isIncreasingLoop)
    {
        // The bounded-range conditions below reason about IV - lowerBound for an IV that
        // counts up from the lower bound; a decreasing IV starting there leaves the range.
        JITDUMP("> Decreasing MD-array bounded-range loop\n");
        return false;
    }

    // We already know that this is either increasing or decreasing loop and the
    // stride is (> 0) or (< 0). Here, just take the abs() value and check if it
    // is beyond the limit.
    int stride = abs(iterInfo->IterConst());

    // For arrays the per-access cloning condition only bounds `limit` by
    // Array.MaxLength (0x7FFFFFC7), which leaves room for the post-step IV
    // up to `limit + s - 1` to fit in INT_MAX as long as `s <= 57`. Larger
    // strides need an explicit overflow guard, same shape as the one used
    // for spans (where Span<>.Length can reach INT_MAX even at small s).
    static_assert(INT32_MAX >= CORINFO_Array_MaxLength);
    const bool largeStride        = (stride >= (INT32_MAX - (CORINFO_Array_MaxLength - 1) + 1));
    const bool needsOverflowGuard = hasSpans || largeStride;

    // If the loop limit is an array length, compute the underlying ArrIndex
    // and queue the deref check once up front. The optional zero-trip guard,
    // the optional overflow guard, and the regular limit conditions all
    // reuse this single ArrIndex.
    //
    ArrIndex* limitArrIndex = nullptr;
    if (iterInfo->HasArrayLengthLimit)
    {
        limitArrIndex = new (getAllocator(CMK_LoopClone)) ArrIndex(getAllocator(CMK_LoopClone));
        if (!iterInfo->ArrLenLimit(this, limitArrIndex))
        {
            JITDUMP("> ArrLen not matching\n");
            return false;
        }

        LC_Array array(LC_Array::Jagged, limitArrIndex, LC_Array::None);
        context->EnsureArrayDerefs(loop->GetIndex())->Push(array);
    }
    else if (iterInfo->HasMDArrayLengthLimit || iterInfo->HasMDArrayBoundedRangeLoop)
    {
        // The conditions below read the limit array's bounds; check it for null first so a
        // null array takes the original loop and throws from the same place it would there.
        unsigned limitMdArrLcl = iterInfo->BoundedRangeArrLcl;
        if (iterInfo->HasMDArrayLengthLimit)
        {
            unsigned mdDim  = 0;
            unsigned mdRank = 0;
            iterInfo->MDArrayLengthLimit(&limitMdArrLcl, &mdDim, &mdRank);
        }

        context->EnsureObjDerefs(loop->GetIndex())->Push(LC_Ident::CreateVar(limitMdArrLcl, TYP_REF));
    }

    // For an increasing loop with stride > 1, the IV after the final in-loop
    // increment is at most `limit + s` (LE) or `limit + s - 1` (LT), so a
    // limit near INT32_MAX would wrap the IV and let the bounds-check-
    // stripped fast clone access memory past the array/span. Bound the limit
    // base accordingly. Decreasing loops are safe via the existing `limit
    // >= 0` condition (post-step IV >= -stride > INT_MIN for any non-absurd
    // stride).
    if ((stride > 1) && isIncreasingLoop && needsOverflowGuard)
    {
        const int     adjustForLE    = (iterInfo->TestOper() == GT_LE) ? 1 : 0;
        const int     offset         = iterInfo->LimitOffset;
        const int64_t maxLimitBase64 = (int64_t)INT32_MAX - stride + 1 - adjustForLE - offset;

        if (iterInfo->HasConstLimit)
        {
            assert(offset == 0);
            const int limitVal = iterInfo->ConstLimit();
            if ((int64_t)limitVal > maxLimitBase64)
            {
                JITDUMP("> Stride %d: const limit %d exceeds overflow bound %lld\n", stride, limitVal,
                        (long long)maxLimitBase64);
                return false;
            }
        }
        else if (iterInfo->HasInvariantLocalLimit)
        {
            const unsigned limitLcl = iterInfo->VarLimit();
            if (offset < 0)
            {
                if (!genActualTypeIsInt(lvaGetDesc(limitLcl)))
                {
                    JITDUMP("> Stride %d: limit var V%02u not TYP_INT-compatible\n", stride, limitLcl);
                    return false;
                }

                // Prevent a negative limit plus a negative offset from wrapping positive.
                LC_Ident     limitVarIdent = LC_Ident::CreateVar(limitLcl, iterInfo->LimitBase()->TypeGet());
                LC_Condition nonNegativeLimitGuard(GT_GE, LC_Expr(limitVarIdent), LC_Expr(LC_Ident::CreateConst(0u)));
                context->EnsureConditions(loop->GetIndex())->Push(nonNegativeLimitGuard);
                JITDUMP("Added stride>1 nonnegative limit guard: V%02u >= 0\n", limitLcl);
            }

            if (maxLimitBase64 >= INT32_MAX)
            {
                JITDUMP("Stride>1 overflow guard trivially holds (offset %d)\n", offset);
            }
            else if (maxLimitBase64 < 0)
            {
                JITDUMP("> Stride %d, offset %d: overflow guard unsatisfiable\n", stride, offset);
                return false;
            }
            else
            {
                if (!genActualTypeIsInt(lvaGetDesc(limitLcl)))
                {
                    JITDUMP("> Stride %d: limit var V%02u not TYP_INT-compatible\n", stride, limitLcl);
                    return false;
                }

                const int    maxLimit      = (int)maxLimitBase64;
                LC_Ident     limitVarIdent = LC_Ident::CreateVar(limitLcl, iterInfo->LimitBase()->TypeGet());
                LC_Ident     maxConstIdent = LC_Ident::CreateConst(static_cast<unsigned>(maxLimit));
                LC_Condition overflowGuard(GT_LE, LC_Expr(limitVarIdent), LC_Expr(maxConstIdent));
                context->EnsureConditions(loop->GetIndex())->Push(overflowGuard);
                JITDUMP("Added stride>1 overflow guard: V%02u <= %d\n", limitLcl, maxLimit);
            }
        }
        else if (iterInfo->HasArrayLengthLimit || iterInfo->HasMDArrayLengthLimit)
        {
            // We only get here for spans or wide strides. The limit is arr.Length + offset, so
            // Array.MaxLength alone does not keep the post-step IV in int (a span can be longer
            // than any array, and a large offset pushes the limit close to INT_MAX).
            // Emit a runtime guard on arr.Length so the fast clone only runs when the
            // post-step IV stays in int; it is elided when trivially true.
            if (maxLimitBase64 >= CORINFO_Array_MaxLength)
            {
                JITDUMP("Stride>1 overflow guard trivially holds for arr.Length (offset %d)\n", offset);
            }
            else if (maxLimitBase64 < 0)
            {
                JITDUMP("> Stride %d, offset %d: arr.Length overflow guard unsatisfiable\n", stride, offset);
                return false;
            }
            else
            {
                LC_Ident arrLenIdent;
                if (iterInfo->HasArrayLengthLimit)
                {
                    assert(limitArrIndex != nullptr);
                    arrLenIdent =
                        LC_Ident::CreateArrAccess(LC_Array(LC_Array::Jagged, limitArrIndex, LC_Array::ArrLen));
                }
                else
                {
                    unsigned mdArrLcl = BAD_VAR_NUM;
                    unsigned mdDim    = 0;
                    unsigned mdRank   = 0;
                    iterInfo->MDArrayLengthLimit(&mdArrLcl, &mdDim, &mdRank);
                    arrLenIdent = CreateMdArrayIdent(this, mdArrLcl, mdDim, mdRank, LC_Array::ArrLen);
                }

                const int    maxLimit      = (int)maxLimitBase64;
                LC_Ident     maxConstIdent = LC_Ident::CreateConst(static_cast<unsigned>(maxLimit));
                LC_Condition overflowGuard(GT_LE, LC_Expr(arrLenIdent), LC_Expr(maxConstIdent));
                context->EnsureConditions(loop->GetIndex())->Push(overflowGuard);
                JITDUMP("Added stride>1 arr.Length overflow guard: <= %d\n", maxLimit);
            }
        }
    }

    // Decreasing loops with unsigned control variables can wrap around to a huge
    // value instead of exiting, if the final decrement steps past 0. For example,
    // "for (uint i = 7; i >= 2; i -= 3)" visits i = 7, 4, then exits (4 - 3 = 1,
    // and 1 >= 2 is false). But "for (uint i = 7; i >= 1; i -= 3)" visits
    // i = 7, 4, 1, then wraps: 1 - 3 underflows to UINT_MAX, and UINT_MAX >= 1
    // is true, so the loop keeps running with i far out of range. This applies
    // even for unit stride: "i >= 0" is never false for unsigned i.
    if (!isIncreasingLoop && iterInfo->TestTree->IsUnsigned())
    {
        bool provenSafe = false;
        if (iterInfo->HasConstInit && iterInfo->HasConstLimit)
        {
            const int constInit  = iterInfo->ConstInitValue;
            const int constLimit = iterInfo->ConstLimit();
            if ((constInit >= 0) && (constLimit >= 0) && (constInit >= constLimit))
            {
                // All the values being cast here are non-negative; by
                // casting, we can add two of them without risking overflow.
                const unsigned uInit   = (unsigned)constInit;
                const unsigned uLimit  = (unsigned)constLimit;
                const unsigned uStride = (unsigned)stride;

                // "remainder" is the difference between the value the IV
                // would land on -- if the test were inclusive -- and
                // constLimit, e.g. decrementing from 7 to a limit of 2 by 3
                // stops at 4 (remainder 4 - 2 == 2); decrementing to a limit
                // of 1 stops exactly at 1 (remainder 0).
                const unsigned remainder = (uInit - uLimit) % uStride;

                // "lastValue" is the lowest value of the IV before the loop
                // exits. For an inclusive ">=" test this is uLimit + remainder
                // (which may be uLimit itself). For an exclusive ">" test, if
                // remainder is 0 then uLimit fails the test, so the lowest
                // value actually visited is uLimit + uStride instead. "!=" is
                // also exclusive in this sense (and only occurs with unit
                // stride, so remainder is always 0 there).
                const bool     testIsExclusive = (iterInfo->TestOper() == GT_GT) || (iterInfo->TestOper() == GT_NE);
                const unsigned lastValue =
                    (testIsExclusive && (remainder == 0)) ? (uLimit + uStride) : (uLimit + remainder);

                // Safe (won't underflow past 0 on the loop's final decrement)
                // iff the lowest value visited is itself >= stride.
                if (lastValue >= uStride)
                {
                    provenSafe = true;
                }
            }
        }

        if (!provenSafe)
        {
            JITDUMP("> Unsigned decreasing loop with stride %d: IV might wrap around 0\n", stride);
            return false;
        }
    }

    // If AnalyzeIteration could not prove the loop condition holds on entry,
    // emit an explicit runtime entry guard as one of the cloning conditions.
    // The fast path is then only entered when "init TestOper limit" holds.
    if (iterInfo->NeedsZeroTripGuard)
    {
        LC_Ident initIdent;
        if (iterInfo->HasConstInit)
        {
            if (iterInfo->ConstInitValue < 0)
            {
                JITDUMP("> NeedsZeroTripGuard: init %d is invalid\n", iterInfo->ConstInitValue);
                return false;
            }
            initIdent = LC_Ident::CreateConst(static_cast<unsigned>(iterInfo->ConstInitValue));
        }
        else
        {
            // Init is unknown statically; use the IV local as it stands at the
            // preheader (the analysis already verified the local is not
            // address-exposed and has no extraneous defs inside the loop, so
            // reading it in the preheader gives the entry value).
            const unsigned initLcl = iterInfo->IterVar;
            if (!genActualTypeIsInt(lvaGetDesc(initLcl)))
            {
                JITDUMP("> NeedsZeroTripGuard: iter var V%02u not compatible with TYP_INT\n", initLcl);
                return false;
            }
            initIdent = LC_Ident::CreateVar(initLcl, iterInfo->Iterator()->TypeGet());
        }

        LC_Ident limitIdent;
        if (iterInfo->HasConstLimit)
        {
            int limit = iterInfo->ConstLimit();
            if (limit < 0)
            {
                JITDUMP("> NeedsZeroTripGuard: limit %d is invalid\n", limit);
                return false;
            }
            limitIdent = LC_Ident::CreateConst(static_cast<unsigned>(limit));
        }
        else if (iterInfo->HasInvariantLocalLimit)
        {
            const unsigned limitLcl = iterInfo->VarLimit();
            if (!genActualTypeIsInt(lvaGetDesc(limitLcl)))
            {
                JITDUMP("> NeedsZeroTripGuard: limit var V%02u not compatible with TYP_INT\n", limitLcl);
                return false;
            }
            limitIdent = LC_Ident::CreateVar(limitLcl, iterInfo->LimitBase()->TypeGet(), iterInfo->LimitOffset);
        }
        else if (iterInfo->HasArrayLengthLimit)
        {
            assert(limitArrIndex != nullptr);
            limitIdent = LC_Ident::CreateArrAccess(LC_Array(LC_Array::Jagged, limitArrIndex, LC_Array::ArrLen),
                                                   iterInfo->LimitOffset);
        }
        else if (iterInfo->HasMDArrayLengthLimit)
        {
            unsigned mdArrLcl = BAD_VAR_NUM;
            unsigned mdDim    = 0;
            unsigned mdRank   = 0;
            iterInfo->MDArrayLengthLimit(&mdArrLcl, &mdDim, &mdRank);

            ArrIndex* mdIndex = new (this, CMK_LoopClone) ArrIndex(getAllocator(CMK_LoopClone));
            mdIndex->arrLcl   = mdArrLcl;
            mdIndex->arrType  = TYP_REF;
            mdIndex->rank     = mdRank;

            LC_Array mdLen(LC_Array::MdArray, mdIndex, (int)mdDim, LC_Array::ArrLen);
            mdLen.mdRank = mdRank;
            limitIdent   = LC_Ident::CreateArrAccess(mdLen, iterInfo->LimitOffset);
        }
        else
        {
            JITDUMP("> NeedsZeroTripGuard: undetected limit\n");
            return false;
        }

        // TestOper() returns the stays-in-loop relop in IV-on-lhs form, already
        // adjusted for IsReversed and ExitedOnTrue. For GT_NE we substitute an
        // ordered relop (LT for increasing, GT for decreasing) so that the
        // runtime guard strictly orders init and limit. Using the raw "init !=
        // limit" form would let a misordered init pass while the fast clone
        // (with bounds checks removed) wraps the IV through the type.
        genTreeOps zeroTripOp = iterInfo->TestOper();
        if (zeroTripOp == GT_NE)
        {
            zeroTripOp = iterInfo->IsIncreasingLoop() ? GT_LT : GT_GT;
        }
        LC_Condition zeroTrip(zeroTripOp, LC_Expr(initIdent), LC_Expr(limitIdent), iterInfo->TestTree->IsUnsigned());
        context->EnsureConditions(loop->GetIndex())->Push(zeroTrip);
        JITDUMP("Added zero-trip guard cloning condition\n");
    }

    LC_Ident ident;
    // Init conditions
    if (iterInfo->HasConstInit)
    {
        // Only allowing non-negative const init at this time.
        // This is because the variable initialized with this constant will be used as an array index,
        // and array indices must be non-negative.
        if (iterInfo->ConstInitValue < 0)
        {
            JITDUMP("> Init %d is invalid\n", iterInfo->ConstInitValue);
            return false;
        }

        if (!isIncreasingLoop)
        {
            // For decreasing loop, the init value needs to be checked against the array length
            ident = LC_Ident::CreateConst(static_cast<unsigned>(iterInfo->ConstInitValue));
        }
    }
    else if (iterInfo->HasMDArrayBoundedRangeLoop)
    {
        // The IV starts at the MD array lower bound. Accesses to that same dimension are checked
        // relative to the lower bound, and any other access requires the lower bound to be zero
        // (see below), so no separate "IV >= 0" condition is needed. Skipping it also allows
        // negative lower bounds.
        assert(isIncreasingLoop);
    }
    else
    {
        // iterVar >= 0
        const unsigned initLcl = iterInfo->IterVar;
        if (!genActualTypeIsInt(lvaGetDesc(initLcl)))
        {
            JITDUMP("> Init var V%02u not compatible with TYP_INT\n", initLcl);
            return false;
        }

        LC_Condition geZero;
        if (isIncreasingLoop)
        {
            geZero = LC_Condition(GT_GE, LC_Expr(LC_Ident::CreateVar(initLcl, iterInfo->Iterator()->TypeGet())),
                                  LC_Expr(LC_Ident::CreateConst(0u)));
        }
        else
        {
            // For decreasing loop, the init value needs to be checked against the array length
            ident  = LC_Ident::CreateVar(initLcl, iterInfo->Iterator()->TypeGet());
            geZero = LC_Condition(GT_GE, LC_Expr(ident), LC_Expr(LC_Ident::CreateConst(0u)));
        }
        context->EnsureConditions(loop->GetIndex())->Push(geZero);
    }

    // Limit Conditions
    if (iterInfo->HasConstLimit)
    {
        int limit = iterInfo->ConstLimit();
        if (limit < 0)
        {
            JITDUMP("> limit %d is invalid\n", limit);
            return false;
        }

        if (isIncreasingLoop)
        {
            // For increasing loop, thelimit value needs to be checked against the array length
            ident = LC_Ident::CreateConst(static_cast<unsigned>(limit));
        }
    }
    else if (iterInfo->HasInvariantLocalLimit)
    {
        const unsigned limitLcl = iterInfo->VarLimit();
        if (!genActualTypeIsInt(lvaGetDesc(limitLcl)))
        {
            JITDUMP("> Limit var V%02u not compatible with TYP_INT\n", limitLcl);
            return false;
        }

        LC_Condition geZero;
        if (isIncreasingLoop)
        {
            // For increasing loop, the limit value needs to be checked against the array length
            ident  = LC_Ident::CreateVar(limitLcl, iterInfo->LimitBase()->TypeGet(), iterInfo->LimitOffset);
            geZero = LC_Condition(GT_GE, LC_Expr(ident), LC_Expr(LC_Ident::CreateConst(0u)));
        }
        else
        {
            geZero = LC_Condition(GT_GE,
                                  LC_Expr(LC_Ident::CreateVar(limitLcl, iterInfo->LimitBase()->TypeGet(),
                                                              iterInfo->LimitOffset)),
                                  LC_Expr(LC_Ident::CreateConst(0u)));
        }

        context->EnsureConditions(loop->GetIndex())->Push(geZero);
    }
    else if (iterInfo->HasArrayLengthLimit)
    {
        assert(limitArrIndex != nullptr);
        if (isIncreasingLoop)
        {
            // For increasing loops the limit value is used as the per-access bound, so it
            // must be compared against the indexed array length. For decreasing loops the
            // upper end of the IV's range is the init value (already set as `ident` in the
            // init-conditions section above) -- overwriting it with the loop test's limit
            // array length would let the fast clone access an unrelated array out of bounds
            // when init > accessArr.Length (see https://github.com/dotnet/runtime/issues/129176).
            ident = LC_Ident::CreateArrAccess(LC_Array(LC_Array::Jagged, limitArrIndex, LC_Array::ArrLen),
                                              iterInfo->LimitOffset);
        }

        // arr.Length is non-negative, but arr.Length + offset can be < 0 when a negative offset exceeds the array
        // length or a positive offset overflows. Array lengths are at most CORINFO_Array_MaxLength, so small positive
        // offsets cannot overflow.
        const bool positiveOffsetCanOverflow =
            iterInfo->LimitOffset > (INT32_MAX - static_cast<int>(CORINFO_Array_MaxLength));
        if ((iterInfo->LimitOffset < 0) || positiveOffsetCanOverflow)
        {
            LC_Ident arrLenIdent =
                LC_Ident::CreateArrAccess(LC_Array(LC_Array::Jagged, limitArrIndex, LC_Array::ArrLen),
                                          iterInfo->LimitOffset);
            LC_Condition geZero(GT_GE, LC_Expr(arrLenIdent), LC_Expr(LC_Ident::CreateConst(0u)));
            context->EnsureConditions(loop->GetIndex())->Push(geZero);
        }
    }
    else if (iterInfo->HasMDArrayLengthLimit)
    {
        // For an MD-array per-dim length limit, build `ident` as a symbolic
        // MDARR_LENGTH so per-access conditions can compare against it.
        unsigned mdArrLcl = BAD_VAR_NUM;
        unsigned mdDim    = 0;
        unsigned mdRank   = 0;
        iterInfo->MDArrayLengthLimit(&mdArrLcl, &mdDim, &mdRank);

        if (isIncreasingLoop)
        {
            ident = CreateMdArrayIdent(this, mdArrLcl, mdDim, mdRank, LC_Array::ArrLen, iterInfo->LimitOffset);
        }

        // As for SZ arrays: the length is non-negative, but length + offset can be < 0 for a
        // negative offset or wrap for a large positive one.
        const bool positiveOffsetCanOverflow =
            iterInfo->LimitOffset > (INT32_MAX - static_cast<int>(CORINFO_Array_MaxLength));
        if ((iterInfo->LimitOffset < 0) || positiveOffsetCanOverflow)
        {
            LC_Ident arrLenIdent =
                CreateMdArrayIdent(this, mdArrLcl, mdDim, mdRank, LC_Array::ArrLen, iterInfo->LimitOffset);
            LC_Condition geZero(GT_GE, LC_Expr(arrLenIdent), LC_Expr(LC_Ident::CreateConst(0u)));
            context->EnsureConditions(loop->GetIndex())->Push(geZero);
        }
    }
    else if (iterInfo->HasMDArrayBoundedRangeLoop)
    {
        // The loop iterates the bounded range of MD-array dim `BoundedRangeDim`
        // of array `BoundedRangeArrLcl`: the IV runs from LowerBound toward
        // UpperBound == LowerBound + Length - 1. Reason about IV - LowerBound,
        // whose limit is Length - 1. For accesses to the SAME (arr, d, r) the
        // per-access condition `Length - 1 <= Length` (LT) or `Length - 1 <
        // Length` (LE) folds statically, stripping all per-dim bounds checks.
        // For accesses to other arrays/dims, LowerBound is required to be zero
        // below, so the IV itself is bounded by Length - 1.
        assert(isIncreasingLoop);
        ident = CreateMdArrayIdent(this, iterInfo->BoundedRangeArrLcl, iterInfo->BoundedRangeDim,
                                   iterInfo->BoundedRangeRank, LC_Array::ArrLen, -1);
    }
    else
    {
        JITDUMP("> Undetected limit\n");
        return false;
    }

    if (iterInfo->HasMDArrayBoundedRangeLoop)
    {
        // The IV starts at the lower bound of some dimension of an MD array. If the IV
        // indexes other arrays, require that source lower bound to be zero so the dimension
        // length also describes the maximum IV value.
        bool requireBoundedRangeLowerBoundZero = false;
        for (unsigned i = 0; i < optInfos->Size(); ++i)
        {
            LcOptInfo* optInfo = optInfos->Get(i);
            if (optInfo->GetOptType() != LcOptInfo::LcMdArray)
            {
                requireBoundedRangeLowerBoundZero = true;
                break;
            }

            LcMdArrayOptInfo* mdArrInfo = optInfo->AsLcMdArrayOptInfo();
            if ((iterInfo->BoundedRangeArrLcl != mdArrInfo->arrLcl) || (iterInfo->BoundedRangeDim != mdArrInfo->dim) ||
                (iterInfo->BoundedRangeRank != mdArrInfo->rank))
            {
                requireBoundedRangeLowerBoundZero = true;
                break;
            }
        }

        if (requireBoundedRangeLowerBoundZero)
        {
            LC_Ident     lowerBound = CreateMdArrayIdent(this, iterInfo->BoundedRangeArrLcl, iterInfo->BoundedRangeDim,
                                                         iterInfo->BoundedRangeRank, LC_Array::LowerBound);
            LC_Condition boundedRangeLowerBoundIsZero(GT_EQ, LC_Expr(lowerBound), LC_Expr(LC_Ident::CreateConst(0u)));
            context->EnsureConditions(loop->GetIndex())->Push(boundedRangeLowerBoundIsZero);
        }

        // The relative reasoning above does not keep the IV itself from overflowing: the VM
        // allows UpperBound == INT32_MAX, so e.g. `i <= UpperBound; i++` would wrap instead of
        // exiting. Require the post-step IV to stay in int. For LE the last IV in the loop is
        // at most UpperBound, for LT/NE at most UpperBound - 1.
        //
        // An empty dimension with LowerBound == INT32_MIN has an UpperBound that wraps to
        // INT32_MAX, so `i < UpperBound` would enter the loop with no valid index. That is the
        // only way UpperBound wraps, so also require UpperBound < INT32_MAX.
        const int     adjustForLT     = (iterInfo->TestOper() == GT_LE) ? 0 : 1;
        const int64_t maxUpperBound64 = min((int64_t)INT32_MAX - stride + adjustForLT, (int64_t)INT32_MAX - 1);
        assert(maxUpperBound64 >= 0);
        LC_Ident upperBound = CreateMdArrayIdent(this, iterInfo->BoundedRangeArrLcl, iterInfo->BoundedRangeDim,
                                                 iterInfo->BoundedRangeRank, LC_Array::UpperBound);
        LC_Ident maxIdent   = LC_Ident::CreateConst(static_cast<unsigned>(maxUpperBound64));
        context->EnsureConditions(loop->GetIndex())->Push(LC_Condition(GT_LE, LC_Expr(upperBound), LC_Expr(maxIdent)));
        JITDUMP("Added MD-array bounded-range overflow guard: UpperBound <= %lld\n", (long long)maxUpperBound64);
    }

    // Increasing loops
    // GT_LT loop test: (start < end) ==> (end <= arrLen)
    // GT_LE loop test: (start <= end) ==> (end < arrLen)
    //
    // GT_NE loop test (stride = +/-1; see IsIncreasing/DecreasingLoop):
    //   For increasing: visited indices are [init..end-1] => guard end <= arrLen (same as LT).
    //     `ident` is the loop's end value, so the per-access condition is (end <= arrLen).
    //   For decreasing: visited indices are [end+1..init] => guard init < arrLen (same as GT).
    //     `ident` is the loop's init value (set in the init-conditions section above and not
    //     overwritten by the GT_NE limit branch), so the per-access condition is
    //     (init < arrLen). This is why the switch below maps decreasing GT_NE to GT_LT.
    //
    // Decreasing loops
    // Always check if iter var is less than array length.
    genTreeOps opLimitCondition;
    switch (iterInfo->TestOper())
    {
        case GT_LT:
            opLimitCondition = GT_LE;
            break;
        case GT_LE:
        case GT_GE:
        case GT_GT:
            opLimitCondition = GT_LT;
            break;
        case GT_NE:
            opLimitCondition = isIncreasingLoop ? GT_LE : GT_LT;
            break;
        default:
            unreached();
    }

    for (unsigned i = 0; i < optInfos->Size(); ++i)
    {
        LcOptInfo* optInfo = optInfos->Get(i);
        switch (optInfo->GetOptType())
        {
            case LcOptInfo::LcJaggedArray:
            {
                LcJaggedArrayOptInfo* arrIndexInfo = optInfo->AsLcJaggedArrayOptInfo();
                LC_Array     arrLen(LC_Array::Jagged, &arrIndexInfo->arrIndex, arrIndexInfo->dim, LC_Array::ArrLen);
                LC_Ident     arrLenIdent = LC_Ident::CreateArrAccess(arrLen);
                LC_Condition cond(opLimitCondition, LC_Expr(ident), LC_Expr(arrLenIdent));
                context->EnsureConditions(loop->GetIndex())->Push(cond);

                // Ensure that this array must be dereference-able, before executing the actual condition.
                LC_Array array(LC_Array::Jagged, &arrIndexInfo->arrIndex, arrIndexInfo->dim, LC_Array::None);
                context->EnsureArrayDerefs(loop->GetIndex())->Push(array);
            }
            break;
            case LcOptInfo::LcSpan:
            {
                LcSpanOptInfo* spanInfo = optInfo->AsLcSpanOptInfo();
                LC_Span        spanLen(&spanInfo->spanIndex);
                LC_Ident       spanLenIdent = LC_Ident::CreateSpanAccess(spanLen);
                LC_Condition   cond(opLimitCondition, LC_Expr(ident), LC_Expr(spanLenIdent));
                context->EnsureConditions(loop->GetIndex())->Push(cond);
            }
            break;
            case LcOptInfo::LcMdArray:
            {
                LcMdArrayOptInfo* mdArrInfo = optInfo->AsLcMdArrayOptInfo();

                // Build a synthetic ArrIndex referring to the MD array local. The
                // MdArray LC_Array path materializes `MDARR_LENGTH(arr, dim, rank)`
                // or `MDARR_LOWER_BOUND(arr, dim, rank)` and only needs the
                // arrLcl + dim + rank — indLcls are unused.
                ArrIndex* mdIndex = new (this, CMK_LoopClone) ArrIndex(getAllocator(CMK_LoopClone));
                mdIndex->arrLcl   = mdArrInfo->arrLcl;
                mdIndex->arrType  = TYP_REF;
                mdIndex->rank     = mdArrInfo->rank;

                context->EnsureObjDerefs(loop->GetIndex())
                    ->Push(LC_Ident::CreateVar(mdArrInfo->arrLcl, mdIndex->arrType));

                if (!iterInfo->HasMDArrayBoundedRangeLoop || (iterInfo->BoundedRangeArrLcl != mdArrInfo->arrLcl) ||
                    (iterInfo->BoundedRangeDim != mdArrInfo->dim) || (iterInfo->BoundedRangeRank != mdArrInfo->rank))
                {
                    // The actual MD check uses origIdx - lowerBound, not origIdx.
                    // Require zero lower bound unless the loop already iterates this range.
                    LC_Array lowerBound(LC_Array::MdArray, mdIndex, (int)mdArrInfo->dim, LC_Array::LowerBound);
                    lowerBound.mdRank = mdArrInfo->rank;
                    LC_Condition lowerBoundIsZero(GT_EQ, LC_Expr(LC_Ident::CreateArrAccess(lowerBound)),
                                                  LC_Expr(LC_Ident::CreateConst(0u)));
                    context->EnsureConditions(loop->GetIndex())->Push(lowerBoundIsZero);
                }

                LC_Array arrLen(LC_Array::MdArray, mdIndex, (int)mdArrInfo->dim, LC_Array::ArrLen);
                arrLen.mdRank            = mdArrInfo->rank;
                LC_Ident     arrLenIdent = LC_Ident::CreateArrAccess(arrLen);
                LC_Condition cond(opLimitCondition, LC_Expr(ident), LC_Expr(arrLenIdent));
                context->EnsureConditions(loop->GetIndex())->Push(cond);
            }
            break;

            case LcOptInfo::LcTypeTest:
            case LcOptInfo::LcMethodAddrTest:
                // handled above
                break;

            default:
                assert(!"Unknown opt type");
                return false;
        }
    }

    // For GT_NE loops (with stride exactly +/-1; see IsIncreasing/DecreasingLoop),
    // the cloned fast path preserves the "i != limit" exit test. If the IV starts
    // past the limit, the loop would wrap around the type and access arbitrary
    // memory because the fast path has its bounds checks removed. Guard the fast
    // path with an ordered "init RELOP limit" condition (init <= limit for
    // increasing, init >= limit for decreasing) so that a misordered init falls
    // back to the slow path with bounds checks.
    if (iterInfo->TestOper() == GT_NE)
    {
        LC_Ident neInitIdent;
        if (iterInfo->HasConstInit)
        {
            assert(iterInfo->ConstInitValue >= 0);
            neInitIdent = LC_Ident::CreateConst(static_cast<unsigned>(iterInfo->ConstInitValue));
        }
        else
        {
            const unsigned initLcl = iterInfo->IterVar;
            assert(genActualTypeIsInt(lvaGetDesc(initLcl)));
            neInitIdent = LC_Ident::CreateVar(initLcl, iterInfo->Iterator()->TypeGet());
        }

        LC_Ident neLimitIdent;
        if (iterInfo->HasConstLimit)
        {
            const int limit = iterInfo->ConstLimit();
            assert(limit >= 0);
            neLimitIdent = LC_Ident::CreateConst(static_cast<unsigned>(limit));
        }
        else if (iterInfo->HasInvariantLocalLimit)
        {
            const unsigned limitLcl = iterInfo->VarLimit();
            assert(genActualTypeIsInt(lvaGetDesc(limitLcl)));
            neLimitIdent = LC_Ident::CreateVar(limitLcl, iterInfo->LimitBase()->TypeGet(), iterInfo->LimitOffset);
        }
        else if (iterInfo->HasArrayLengthLimit)
        {
            assert(limitArrIndex != nullptr);
            neLimitIdent = LC_Ident::CreateArrAccess(LC_Array(LC_Array::Jagged, limitArrIndex, LC_Array::ArrLen),
                                                     iterInfo->LimitOffset);
        }
        else if (iterInfo->HasMDArrayLengthLimit)
        {
            unsigned mdArrLcl = BAD_VAR_NUM;
            unsigned mdDim    = 0;
            unsigned mdRank   = 0;
            iterInfo->MDArrayLengthLimit(&mdArrLcl, &mdDim, &mdRank);
            neLimitIdent = CreateMdArrayIdent(this, mdArrLcl, mdDim, mdRank, LC_Array::ArrLen, iterInfo->LimitOffset);
        }
        else
        {
            // Compare relative to the lower bound: the IV starts at LowerBound (relative 0)
            // and the limit is UpperBound (relative Length - 1).
            assert(iterInfo->HasMDArrayBoundedRangeLoop);
            neInitIdent  = LC_Ident::CreateConst(0u);
            neLimitIdent = CreateMdArrayIdent(this, iterInfo->BoundedRangeArrLcl, iterInfo->BoundedRangeDim,
                                              iterInfo->BoundedRangeRank, LC_Array::ArrLen, -1);
        }

        const genTreeOps cmpOp = isIncreasingLoop ? GT_LE : GT_GE;
        LC_Condition     initLimitCond(cmpOp, LC_Expr(neInitIdent), LC_Expr(neLimitIdent));
        context->EnsureConditions(loop->GetIndex())->Push(initLimitCond);
        JITDUMP("Added NE init-vs-limit cloning condition\n");
    }

    JITDUMP("Conditions: ");
    DBEXEC(verbose, context->PrintConditions(loop->GetIndex()));
    JITDUMP("\n");

    return true;
}

//------------------------------------------------------------------------------------
// optComputeDerefConditions: Derive loop cloning conditions for dereferencing arrays.
//
// Arguments:
//     loop    - the current loop for which conditions are derived.
//     context - data structure where all loop cloning info is kept.
//
// Return Value:
//     "false" if conditions cannot be obtained. "true" otherwise.
//     The deref conditions are updated in the "derefConditions"[loopNum] field
//     of the "context" parameter.
//
// Definition of Deref Conditions:
//     To be able to check for the loop cloning condition that (limitVar <= a.len)
//     we should first be able to dereference "a". i.e., "a" is non-null.
//
//     Example:
//
//     for (i in 0..n)
//       for (j in 0..n)
//         for (k in 0..n)      // Inner most loop is being cloned. Cloning needs to check if
//                              // (n <= a[i][j].len) and other safer conditions to take the fast path
//           a[i][j][k] = 0
//
//     Now, we want to deref a[i][j] to invoke length operator on it to perform the cloning fast path check.
//     This involves deref of (a), (a[i]), (a[i][j]), therefore, the following should first
//     be true to do the deref.
//
//     (a != null) && (i < a.len) && (a[i] != null) && (j < a[i].len) && (a[i][j] != null) --> condition set (1)
//
//     Note the short circuiting AND. Implication: these conditions should be performed in separate
//     blocks each of which will branch to slow path if the condition evaluates to false.
//
//     Now, imagine a situation where, in the inner loop above, in addition to "a[i][j][k] = 0" we
//     also have:
//        a[x][y][k] = 20
//     where x and y are parameters, then our conditions will have to include:
//        (x < a.len) &&
//        (y < a[x].len)
//     in addition to the above conditions (1) to get rid of bounds check on index 'k'
//
//     But these conditions can be checked together with conditions
//     (i < a.len) without a need for a separate block. In summary, the conditions will be:
//
//     (a != null) &&
//     ((i < a.len) & (x < a.len)) &&      <-- Note the bitwise AND here.
//     (a[i] != null & a[x] != null) &&    <-- Note the bitwise AND here.
//     (j < a[i].len & y < a[x].len) &&    <-- Note the bitwise AND here.
//     (a[i][j] != null & a[x][y] != null) <-- Note the bitwise AND here.
//
//     This naturally yields a tree style pattern, where the nodes of the tree are
//     the array and indices respectively.
//
//     Example:
//         a => {
//             i => {
//                 j => {
//                     k => {}
//                 }
//             },
//             x => {
//                 y => {
//                     k => {}
//                 }
//             }
//         }
//
//         Notice that the variables in the same levels can have their conditions combined in the
//         same block with a bitwise AND. Whereas, the conditions in consecutive levels will be
//         combined with a short-circuiting AND (i.e., different basic blocks).
//
//  Operation:
//      Construct a tree of array indices and the array which will generate the optimal
//      conditions for loop cloning.
//
//      a[i][j][k], b[i] and a[i][y][k] are the occurrences in the loop. Then, the tree should be:
//
//      a => {
//          i => {
//              j => {
//                  k => {}
//              },
//              y => {
//                  k => {}
//              },
//          }
//      },
//      b => {
//          i => {}
//      }
//
//      In this method, we will construct such a tree by descending depth first into the array
//      index operation and forming a tree structure as we encounter the array or the index variables.
//
//      This tree structure will then be used to generate conditions like below:
//      (a != null) & (b != null) &&       // from the first level of the tree.
//
//      (i < a.len) & (i < b.len) &&       // from the second level of the tree. Levels can be combined.
//      (a[i] != null) & (b[i] != null) && // from the second level of the tree.
//
//      (j < a[i].len) & (y < a[i].len) &&       // from the third level.
//      (a[i][j] != null) & (a[i][y] != null) && // from the third level.
//
//      and so on.
//
bool Compiler::optComputeDerefConditions(FlowGraphNaturalLoop* loop, LoopCloneContext* context)
{
    // Get the dereference-able arrays and objects.
    JitExpandArrayStack<LC_Array>* const arrayDeref = context->EnsureArrayDerefs(loop->GetIndex());
    JitExpandArrayStack<LC_Ident>* const objDeref   = context->EnsureObjDerefs(loop->GetIndex());

    // Generate the array dereference checks.
    //
    // For each array in the dereference list, construct a tree,
    // where the arrayDerefNodes are array and index variables and an edge 'u-v'
    // exists if a node 'v' indexes node 'u' directly as in u[v] or an edge
    // 'u-v-w' transitively if u[v][w] occurs.
    //
    JitExpandArrayStack<LC_ArrayDeref*> arrayDerefNodes(getAllocator(CMK_LoopClone));
    int                                 maxRank = -1;

    for (unsigned i = 0; i < arrayDeref->Size(); ++i)
    {
        LC_Array& array = (*arrayDeref)[i];

        // First populate the array base variable.
        LC_ArrayDeref* node = LC_ArrayDeref::Find(&arrayDerefNodes, array.arrIndex->arrLcl);
        if (node == nullptr)
        {
            node = new (getAllocator(CMK_LoopClone)) LC_ArrayDeref(array, 0 /*level*/);
            arrayDerefNodes.Push(node);
        }

        // For each dimension (level) for the array, populate the tree with the variable
        // from that dimension.
        unsigned rank = (unsigned)array.GetDimRank();
        for (unsigned i = 0; i < rank; ++i)
        {
            node->EnsureChildren(getAllocator(CMK_LoopClone));
            LC_ArrayDeref* tmp = node->Find(array.arrIndex->indLcls[i]);
            if (tmp == nullptr)
            {
                tmp = new (getAllocator(CMK_LoopClone)) LC_ArrayDeref(array, node->level + 1);
                node->children->Push(tmp);
            }

            // Descend one level down.
            node = tmp;
        }

        // Keep the maxRank of all array dereferences.
        maxRank = max((int)rank, maxRank);
    }

#ifdef DEBUG
    if (verbose)
    {
        if (arrayDerefNodes.Size() > 0)
        {
            printf("Array deref condition tree:\n");
            for (unsigned i = 0; i < arrayDerefNodes.Size(); ++i)
            {
                arrayDerefNodes[i]->Print();
                printf("\n");
            }
        }
        else
        {
            printf("No array deref conditions\n");
        }
    }
#endif

    if (arrayDeref->Size() > 0)
    {
        // If we have array derefs we should have set maxRank.
        //
        assert(maxRank != -1);

        // First level will always yield the null-check, since it is made of the array base variables.
        // All other levels (dimensions) will yield two conditions ex: ((unsigned) i < a.length && a[i] != null)
        // So add 1 after rank * 2.
        const unsigned condBlocks = (unsigned)maxRank * 2 + 1;

        // Heuristic to not create too many blocks. Defining as 3 allows, effectively, loop cloning on
        // doubly-nested loops.
        // REVIEW: make this based on a COMPlus configuration, at least for debug?
        const unsigned maxAllowedCondBlocks = 3;
        if (condBlocks > maxAllowedCondBlocks)
        {
            JITDUMP("> Too many condition blocks (%u > %u)\n", condBlocks, maxAllowedCondBlocks);
            return false;
        }

        // Derive conditions into an 'array of level x array of conditions' i.e., levelCond[levels][conds]
        JitExpandArrayStack<JitExpandArrayStack<LC_Condition>*>* levelCond =
            context->EnsureBlockConditions(loop->GetIndex(), condBlocks);
        for (unsigned i = 0; i < arrayDerefNodes.Size(); ++i)
        {
            arrayDerefNodes[i]->DeriveLevelConditions(levelCond);
        }
    }

    if (objDeref->Size() > 0)
    {
        JitExpandArrayStack<JitExpandArrayStack<LC_Condition>*>* levelCond =
            context->EnsureBlockConditions(loop->GetIndex(), 1);

        for (unsigned i = 0; i < objDeref->Size(); ++i)
        {
            // ObjDeref array has indir(lcl), we want lcl.
            //
            LC_Ident& mtIndirIdent = (*objDeref)[i];
            LC_Ident  ident        = LC_Ident::CreateVar(mtIndirIdent.LclNum(), mtIndirIdent.lclType);
            (*levelCond)[0]->Push(
                LC_Condition(GT_NE, LC_Expr(ident), LC_Expr(LC_Ident::CreateNull(mtIndirIdent.lclType))));
        }
    }

    DBEXEC(verbose, context->PrintBlockConditions(loop->GetIndex()));

    return true;
}

#ifdef DEBUG
//----------------------------------------------------------------------------
// optDebugLogLoopCloning:  Insert a call to jithelper that prints a message.
//
// Arguments:
//      block        - the block in which the helper call needs to be inserted.
//      insertBefore - the stmt before which the helper call will be inserted.
//
void Compiler::optDebugLogLoopCloning(BasicBlock* block, Statement* insertBefore)
{
    if (JitConfig.JitDebugLogLoopCloning() == 0)
    {
        return;
    }
    GenTree*   logCall = gtNewHelperCallNode(CORINFO_HELP_DEBUG_LOG_LOOP_CLONING, TYP_VOID);
    Statement* stmt    = fgNewStmtFromTree(logCall);
    fgInsertStmtBefore(block, insertBefore, stmt);
    fgMorphBlockStmt(block, stmt DEBUGARG("Debug log loop cloning"));
}
#endif // DEBUG

//------------------------------------------------------------------------
// optPerformStaticOptimizations: Perform the optimizations for the optimization
//      candidates gathered during the cloning phase.
//
// Arguments:
//     loop        - the current loop for which the optimizations are performed.
//     context     - data structure where all loop cloning info is kept.
//     dynamicPath - If true, the optimization is performed in the fast path among the
//                   cloned loops. If false, it means this is the only path (i.e.,
//                   there is no slow path.)
//
// Operation:
//      Perform the optimizations on the fast path i.e., the path in which the
//      optimization candidates were collected at the time of identifying them.
//      The candidates store all the information necessary (the tree/stmt/block
//      they are from) to perform the optimization.
//
// Assumption:
//      The unoptimized path is either already cloned when this method is called or
//      there is no unoptimized path (got eliminated statically.) So this method
//      performs the optimizations assuming that the path in which the candidates
//      were collected is the fast path in which the optimizations will be performed.
//
void Compiler::optPerformStaticOptimizations(FlowGraphNaturalLoop*     loop,
                                             LoopCloneContext* context DEBUGARG(bool dynamicPath))
{
    JitExpandArrayStack<LcOptInfo*>* optInfos = context->GetLoopOptInfo(loop->GetIndex());
    assert(optInfos != nullptr);
    for (unsigned i = 0; i < optInfos->Size(); ++i)
    {
        LcOptInfo* optInfo = optInfos->Get(i);
        switch (optInfo->GetOptType())
        {
            case LcOptInfo::LcJaggedArray:
            {
                LcJaggedArrayOptInfo* arrIndexInfo = optInfo->AsLcJaggedArrayOptInfo();
                compCurBB                          = arrIndexInfo->arrIndex.useBlock;

                // Remove all bounds checks for this array up to (and including) `arrIndexInfo->dim`. So, if that is 1,
                // Remove rank 0 and 1 bounds checks.

                for (unsigned dim = 0; dim <= arrIndexInfo->dim; dim++)
                {
                    GenTree* bndsChkNode = arrIndexInfo->arrIndex.bndsChks[dim];

#ifdef DEBUG
                    if (verbose)
                    {
                        printf("Remove bounds check ");
                        printTreeID(bndsChkNode->gtGetOp1());
                        printf(" for " FMT_STMT ", dim% d, ", arrIndexInfo->stmt->GetID(), dim);
                        arrIndexInfo->arrIndex.Print();
                        printf(", bounds check nodes: ");
                        arrIndexInfo->arrIndex.PrintBoundsCheckNodes();
                        printf("\n");
                    }
#endif // DEBUG

                    if (bndsChkNode->gtGetOp1()->OperIs(GT_BOUNDS_CHECK))
                    {
                        // This COMMA node will only represent a bounds check if we've haven't already removed this
                        // bounds check in some other nesting cloned loop. For example, consider:
                        //   for (i = 0; i < x; i++)
                        //      for (j = 0; j < y; j++)
                        //         a[i][j] = i + j;
                        // If the outer loop is cloned first, it will remove the a[i] bounds check from the optimized
                        // path. Later, when the inner loop is cloned, we want to remove the a[i][j] bounds check. If
                        // we clone the inner loop, we know that the a[i] bounds check isn't required because we'll add
                        // it to the loop cloning conditions. On the other hand, we can clone a loop where we get rid of
                        // the nested bounds check but nobody has gotten rid of the outer bounds check. As before, we
                        // know the outer bounds check is not needed because it's been added to the cloning conditions,
                        // so we can get rid of the bounds check here.
                        //
                        optRemoveCommaBasedRangeCheck(bndsChkNode, arrIndexInfo->stmt);
                    }
                    else
                    {
                        JITDUMP("  Bounds check already removed\n");

                        // If the bounds check node isn't there, it better have been converted to a GT_NOP.
                        assert(bndsChkNode->gtGetOp1()->OperIs(GT_NOP));
                    }
                }

                DBEXEC(dynamicPath, optDebugLogLoopCloning(arrIndexInfo->arrIndex.useBlock, arrIndexInfo->stmt));
            }
            break;
            case LcOptInfo::LcSpan:
            {
                LcSpanOptInfo* spanIndexInfo = optInfo->AsLcSpanOptInfo();
                compCurBB                    = spanIndexInfo->spanIndex.useBlock;
                GenTree* bndsChkNode         = spanIndexInfo->spanIndex.bndsChk;

#ifdef DEBUG
                if (verbose)
                {
                    printf("Remove bounds check ");
                    printTreeID(bndsChkNode->gtGetOp1());
                    printf(" for " FMT_STMT ", ", spanIndexInfo->stmt->GetID());
                    spanIndexInfo->spanIndex.Print();
                    printf(", bounds check nodes: ");
                    spanIndexInfo->spanIndex.PrintBoundsCheckNode();
                    printf("\n");
                }
#endif // DEBUG

                if (bndsChkNode->gtGetOp1()->OperIs(GT_BOUNDS_CHECK))
                {
                    optRemoveCommaBasedRangeCheck(bndsChkNode, spanIndexInfo->stmt);
                }
                else
                {
                    JITDUMP("  Bounds check already removed\n");

                    // If the bounds check node isn't there, it better have been converted to a GT_NOP.
                    assert(bndsChkNode->gtGetOp1()->OperIs(GT_NOP));
                }
                DBEXEC(dynamicPath, optDebugLogLoopCloning(spanIndexInfo->spanIndex.useBlock, spanIndexInfo->stmt));
            }
            break;
            case LcOptInfo::LcMdArray:
            {
                LcMdArrayOptInfo* mdInfo = optInfo->AsLcMdArrayOptInfo();
                compCurBB                = mdInfo->useBlock;
                // The outer COMMA is COMMA(STORE_LCL_VAR(effIdx, SUB), COMMA(BOUNDS_CHECK, LCL_VAR effIdx)).
                // optRemoveCommaBasedRangeCheck wants the inner COMMA whose op1 is the BOUNDS_CHECK.
                GenTree* innerComma = mdInfo->bndsChkComma->gtGetOp2();
                assert(innerComma->OperIs(GT_COMMA));
                if (innerComma->gtGetOp1()->OperIs(GT_BOUNDS_CHECK))
                {
                    JITDUMP("Remove MD bounds check ");
                    DBEXEC(verbose, printTreeID(innerComma->gtGetOp1()));
                    JITDUMP(" for " FMT_STMT " V%02u dim %u\n", mdInfo->stmt->GetID(), mdInfo->arrLcl, mdInfo->dim);
                    optRemoveCommaBasedRangeCheck(innerComma, mdInfo->stmt);
                }
                else
                {
                    JITDUMP("  MD bounds check already removed\n");
                    assert(innerComma->gtGetOp1()->OperIs(GT_NOP));
                }

                // With the check gone, the effective-index temp only feeds the address computation.
                // Use its value directly so the invariant parts of the address are visible to hoisting.
                // Cloning also checked that this dimension's lower bound is zero, unless the loop
                // iterates the dimension's own bounded range.
                NaturalLoopIterInfo* iterInfo = context->GetLoopIterInfo(loop->GetIndex());
                const bool           lowerBoundIsZero =
                    !iterInfo->HasMDArrayBoundedRangeLoop || (iterInfo->BoundedRangeArrLcl != mdInfo->arrLcl) ||
                    (iterInfo->BoundedRangeDim != mdInfo->dim) || (iterInfo->BoundedRangeRank != mdInfo->rank);
                GenTree*     outerComma = mdInfo->bndsChkComma;
                FindLinkData link       = gtFindLink(mdInfo->stmt, outerComma);
                // Only fold the expected `COMMA(STORE tmp = idx - lowerBound, COMMA(NOP, tmp))` shape.
                GenTree* const store = outerComma->gtGetOp1();
                GenTree* const value = innerComma->gtGetOp2();
                if ((link.result != nullptr) && innerComma->gtGetOp1()->OperIs(GT_NOP) &&
                    store->OperIs(GT_STORE_LCL_VAR) && value->OperIs(GT_LCL_VAR) &&
                    (value->AsLclVar()->GetLclNum() == store->AsLclVar()->GetLclNum()))
                {
                    GenTree* effIdx = store->AsLclVar()->Data();
                    if (lowerBoundIsZero && effIdx->OperIs(GT_SUB) && effIdx->gtGetOp2()->OperIs(GT_MDARR_LOWER_BOUND))
                    {
                        effIdx = effIdx->gtGetOp1();
                    }
                    *link.result = effIdx;
                }

                context->mdArrayStmts.push_back(mdInfo->stmt);

                // Cloning checked that the array is non-null, so element accesses based on it cannot fault.
                // Keep them ordered after the cloning checks.
                struct MarkNonFaultingVisitor : GenTreeVisitor<MarkNonFaultingVisitor>
                {
                    enum
                    {
                        DoPreOrder = true,
                    };

                    unsigned m_arrLcl;

                    MarkNonFaultingVisitor(Compiler* comp, unsigned arrLcl)
                        : GenTreeVisitor(comp)
                        , m_arrLcl(arrLcl)
                    {
                    }

                    fgWalkResult PreOrderVisit(GenTree** use, GenTree* user)
                    {
                        GenTree* node = *use;
                        if (node->OperIs(GT_IND, GT_STOREIND))
                        {
                            GenTree* addr = node->AsIndir()->Addr();
                            if (addr->OperIs(GT_ADD) && (IsArrLcl(addr->gtGetOp1()) || IsArrLcl(addr->gtGetOp2())))
                            {
                                node->gtFlags |= GTF_IND_NONFAULTING;
                                node->SetHasOrderingSideEffect();
                                node->gtFlags &= ~GTF_EXCEPT;
                            }
                        }
                        return WALK_CONTINUE;
                    }

                    bool IsArrLcl(GenTree* tree)
                    {
                        return tree->OperIs(GT_LCL_VAR) && (tree->AsLclVar()->GetLclNum() == m_arrLcl);
                    }
                };

                MarkNonFaultingVisitor visitor(this, mdInfo->arrLcl);
                visitor.WalkTree(mdInfo->stmt->GetRootNodePointer(), nullptr);
                gtUpdateStmtSideEffects(mdInfo->stmt);

                DBEXEC(dynamicPath, optDebugLogLoopCloning(mdInfo->useBlock, mdInfo->stmt));
            }
            break;
            case LcOptInfo::LcTypeTest:
            case LcOptInfo::LcMethodAddrTest:
            {
                Statement*    stmt;
                GenTreeIndir* indir;

                if (optInfo->GetOptType() == LcOptInfo::LcTypeTest)
                {
                    LcTypeTestOptInfo* typeTestInfo = optInfo->AsLcTypeTestOptInfo();
                    stmt                            = typeTestInfo->stmt;
                    indir                           = typeTestInfo->methodTableIndir;
                }
                else
                {
                    LcMethodAddrTestOptInfo* methodTestInfo = optInfo->AsLcMethodAddrTestOptInfo();
                    stmt                                    = methodTestInfo->stmt;
                    indir                                   = methodTestInfo->delegateAddressIndir;
                }

                JITDUMP("Updating flags on GDV guard inside hot loop. Before:\n");
                DISPSTMT(stmt);

                indir->gtFlags |= GTF_IND_NONFAULTING;
                indir->SetHasOrderingSideEffect();
                indir->gtFlags &= ~GTF_EXCEPT;
                assert(fgNodeThreading == NodeThreading::None);
                gtUpdateStmtSideEffects(stmt);

                JITDUMP("After:\n");
                DISPSTMT(stmt);

                break;
            }

            default:
                break;
        }
    }
}

//----------------------------------------------------------------------------
// optIsLoopClonable: Determine whether this loop can be cloned.
//
// Arguments:
//      loop - loop index which needs to be checked if it can be cloned.
//
// Return Value:
//      Returns true if the loop can be cloned. If it returns false,
//      it prints a message to the JIT dump describing why the loop can't be cloned.
//
bool Compiler::optIsLoopClonable(FlowGraphNaturalLoop* loop, LoopCloneContext* context)
{
    if (loop->GetHeader()->isRunRarely())
    {
        JITDUMP("Loop cloning: rejecting loop " FMT_LP ". Loop is cold.\n", loop->GetIndex());
        return false;
    }

    const bool           requireIterable = !doesMethodHaveGuardedDevirtualization();
    NaturalLoopIterInfo* iterInfo        = context->GetLoopIterInfo(loop->GetIndex());

    if (requireIterable && (iterInfo == nullptr))
    {
        JITDUMP("Loop cloning: rejecting loop " FMT_LP ". Could not analyze iteration.\n", loop->GetIndex());
        return false;
    }

    bool cloneLoopsWithEH = true;
    INDEBUG(cloneLoopsWithEH = (JitConfig.JitCloneLoopsWithEH() > 0);)
    INDEBUG(const char* reason);

    if (cloneLoopsWithEH)
    {
        if (!loop->CanDuplicateWithEH(INDEBUG(&reason)))
        {
            JITDUMP("Loop cloning: rejecting loop " FMT_LP ": %s\n", loop->GetIndex(), reason);
            return false;
        }
    }
    else if (!loop->CanDuplicate(INDEBUG(&reason)))
    {
        JITDUMP("Loop cloning: rejecting loop " FMT_LP ": %s\n", loop->GetIndex(), reason);
        return false;
    }

    // Is the entry block a handler or filter start?  If so, then if we cloned, we could create a jump
    // into the middle of a handler (to go to the cloned copy.)  Reject.
    // TODO: This seems like it can be deleted. If the header is the beginning
    // of a handler then the loop should be fully contained within the handler,
    // and the cloned loop will also be in the handler.
    if (bbIsHandlerBeg(loop->GetHeader()))
    {
        JITDUMP("Loop cloning: rejecting loop " FMT_LP ". Header block is a handler start.\n", loop->GetIndex());
        return false;
    }

    // Loop canonicalization should have ensured that there is a unique preheader.
    assert(loop->EntryEdges().size() == 1);
    BasicBlock* preheader = loop->EntryEdge(0)->getSourceBlock();

    // If the preheader and header are in different EH regions, reject.
    if (!BasicBlock::sameEHRegion(preheader, loop->GetHeader()))
    {
        JITDUMP("Loop cloning: rejecting loop " FMT_LP ". Preheader and header blocks are in different EH regions.\n",
                loop->GetIndex());
        return false;
    }
    assert(!requireIterable || !lvaVarAddrExposed(iterInfo->IterVar));

    if (requireIterable)
    {
        assert(iterInfo->HasConstLimit || iterInfo->HasInvariantLocalLimit || iterInfo->HasArrayLengthLimit ||
               iterInfo->HasMDArrayLengthLimit || iterInfo->HasMDArrayBoundedRangeLoop);

        // TODO-CQ: Handle other loops like:
        // - The ones whose limit operator is "==" or "!="
        // - The incrementing operator is multiple and divide
        // - The ones that are inverted are not handled here for cases like "i *= 2" because
        //   they are converted to "i + i".
        if (!iterInfo->IsIncreasingLoop() && !iterInfo->IsDecreasingLoop())
        {
            JITDUMP("Loop cloning: rejecting loop " FMT_LP
                    ". Loop test (%s) doesn't agree with the direction (%s) of the loop.\n",
                    loop->GetIndex(), GenTree::OpName(iterInfo->TestOper()), GenTree::OpName(iterInfo->IterOper()));
            return false;
        }

#ifdef DEBUG
        const unsigned ivLclNum = iterInfo->IterVar;
        GenTree* const op1      = iterInfo->Iterator();
        assert(op1->OperIs(GT_LCL_VAR) && (op1->AsLclVarCommon()->GetLclNum() == ivLclNum));
#endif
    }

    return true;
}

//--------------------------------------------------------------------------------------------------
// optInsertLoopChoiceConditions: Insert the loop conditions for a loop after the loop head.
//
// Arguments:
//      context       - loop cloning context variable
//      loop          - the loop
//      slowPreheader - the slow path loop preheader, where the condition failures branch
//      insertAfter   - insert the conditions after this block
//
// Return Value:
//      The last condition block added.
//
// Operation:
//      Create the following structure.
//
//      [insertAfter]
//      !cond0        -?> slowPreheader
//      !cond1        -?> slowPreheader
//      ...
//      !condn        -?> slowPreheader
//      ...
//      slowPreheader --> slowHeader
//
BasicBlock* Compiler::optInsertLoopChoiceConditions(LoopCloneContext*     context,
                                                    FlowGraphNaturalLoop* loop,
                                                    BasicBlock*           slowPreheader,
                                                    BasicBlock*           insertAfter)
{
    JITDUMP("Inserting loop " FMT_LP " loop choice conditions\n", loop->GetIndex());
    assert(slowPreheader != nullptr);

    // Count all cond blocks the chain will install (block conditions + cloning conditions),
    // so CondToStmtInBlock can size per-block likelihoods against the full chain length.
    //
    unsigned totalCondsInChain = 0;
    if (context->HasBlockConditions(loop->GetIndex()))
    {
        JitExpandArrayStack<JitExpandArrayStack<LC_Condition>*>* const levelCond =
            context->GetBlockConditions(loop->GetIndex());
        for (unsigned i = 0; i < levelCond->Size(); ++i)
        {
            totalCondsInChain += (*levelCond)[i]->Size();
        }
    }
    totalCondsInChain += context->GetConditions(loop->GetIndex())->Size();
    assert(totalCondsInChain > 0);

    if (context->HasBlockConditions(loop->GetIndex()))
    {
        JitExpandArrayStack<JitExpandArrayStack<LC_Condition>*>* levelCond =
            context->GetBlockConditions(loop->GetIndex());
        for (unsigned i = 0; i < levelCond->Size(); ++i)
        {
            JITDUMP("Adding loop " FMT_LP " level %u block conditions\n    ", loop->GetIndex(), i);
            DBEXEC(verbose, context->PrintBlockLevelConditions(i, (*levelCond)[i]));
            insertAfter =
                context->CondToStmtInBlock(this, *((*levelCond)[i]), slowPreheader, insertAfter, totalCondsInChain);
        }
    }

    // Finally insert cloning conditions after all deref conditions have been inserted.
    JITDUMP("Adding loop " FMT_LP " cloning conditions\n    ", loop->GetIndex());
    DBEXEC(verbose, context->PrintConditions(loop->GetIndex()));
    JITDUMP("\n");
    insertAfter = context->CondToStmtInBlock(this, *(context->GetConditions(loop->GetIndex())), slowPreheader,
                                             insertAfter, totalCondsInChain);

    return insertAfter;
}

//------------------------------------------------------------------------
// optCloneLoop: Perform the mechanical cloning of the specified loop
//
// Arguments:
//    loop    - The loop to clone
//    context - data structure where all loop cloning info is kept.
//
void Compiler::optCloneLoop(FlowGraphNaturalLoop* loop, LoopCloneContext* context)
{
#ifdef DEBUG
    if (verbose)
    {
        printf("\nCloning ");
        FlowGraphNaturalLoop::Dump(loop);
    }
#endif

    bool cloneLoopsWithEH = true;
    INDEBUG(cloneLoopsWithEH = (JitConfig.JitCloneLoopsWithEH() > 0);)

    assert(loop->EntryEdges().size() == 1);
    BasicBlock* preheader = loop->EntryEdge(0)->getSourceBlock();

    // We're going to transform this loop:
    //
    // preheader --> header
    //
    // to this pair of loops:
    //
    // preheader ?-> slow preheader (all loop failure conditions branch to new slow path loop preheader)
    // fast preheader --> header (fast loop)
    // ...
    // slow preheader --> slow header

    // Make a new pre-header block for the fast loop.
    JITDUMP("Create new preheader block for fast loop\n");

    BasicBlock* fastPreheader = fgNewBBafter(BBJ_ALWAYS, preheader, /*extendRegion*/ true);
    JITDUMP("Adding " FMT_BB " after " FMT_BB "\n", fastPreheader->bbNum, preheader->bbNum);
    fastPreheader->inheritWeight(preheader);

    assert(preheader->KindIs(BBJ_ALWAYS));
    assert(preheader->TargetIs(loop->GetHeader()));

    FlowEdge* const oldEdge = preheader->GetTargetEdge();
    fgReplacePred(oldEdge, fastPreheader);
    fastPreheader->SetTargetEdge(oldEdge);

    JITDUMP("Replace " FMT_BB " -> " FMT_BB " with " FMT_BB " -> " FMT_BB "\n", preheader->bbNum,
            loop->GetHeader()->bbNum, fastPreheader->bbNum, loop->GetHeader()->bbNum);

    // We are going to create blocks after the lexical last block. If it falls
    // out of the loop then insert an explicit jump and insert after that
    // instead.
    // bottom [lexically last block of loop, fallthrough]
    // bottomNext
    // ... slow cloned loop (not yet inserted)
    //    =>
    // bottom [lexically last block of loop, fallthrough]
    // bottomRedirBlk [BBJ_ALWAYS --> bottomNext]
    // ... slow cloned loop (not yet inserted)
    // bottomNext
    BasicBlock* bottom              = loop->GetLexicallyBottomMostBlock();
    BasicBlock* beforeSlowPreheader = bottom;

    // Ensure the slow loop preheader ends up in the same EH region
    // as the preheader.
    //
    bool           inTry           = false;
    unsigned const enclosingRegion = ehGetMostNestedRegionIndex(preheader, &inTry);
    if (!BasicBlock::sameEHRegion(beforeSlowPreheader, preheader))
    {
        // The lexical bottom may be in a nested region, so start searching from the fast preheader,
        // which is guaranteed to be in the target region.
        beforeSlowPreheader = fgFindInsertPoint(enclosingRegion, inTry, fastPreheader, /* endBlk */ nullptr,
                                                /* nearBlk */ bottom, /* jumpBlk */ nullptr, /* runRarely */ false);
    }

    // Create a new preheader for the slow loop immediately before the slow
    // loop itself. All failed conditions will branch to the slow preheader.
    // The slow preheader will unconditionally branch to the slow loop header.
    // This puts the slow loop in the canonical loop form.
    //
    // The slow preheader needs to go in the same EH region as the preheader.
    //
    JITDUMP("Create unique preheader for slow path loop\n");
    const bool  extendRegion  = BasicBlock::sameEHRegion(beforeSlowPreheader, preheader);
    BasicBlock* slowPreheader = fgNewBBafter(BBJ_ALWAYS, beforeSlowPreheader, extendRegion);
    JITDUMP("Adding " FMT_BB " after " FMT_BB "\n", slowPreheader->bbNum, beforeSlowPreheader->bbNum);
    slowPreheader->inheritWeight(preheader);
    slowPreheader->scaleBBWeight(LoopCloneContext::slowPathWeightScaleFactor);

    // If we didn't extend the region above (because the beforeSlowPreheader
    // block was in some enclosed EH region), put the slow preheader
    // into the appropriate region, and make appropriate extent updates.
    //
    // The slow preheader was inserted lexically after `beforeSlowPreheader`
    // but logically lives in `preheader`'s EH region. Any enclosing region
    // whose lex-last is `beforeSlowPreheader` must be extended to cover the
    // slow preheader so that the subsequent DuplicateWithEH call can in turn
    // extend those regions to also cover the cloned slow-path blocks.
    //
    if (!extendRegion)
    {
        slowPreheader->copyEHRegion(preheader);

        if (enclosingRegion != 0)
        {
            EHblkDsc* const ebd = ehGetDsc(enclosingRegion - 1);
            for (EHblkDsc* const HBtab : EHClauses(this, ebd))
            {
                if (HBtab->ebdTryLast == beforeSlowPreheader)
                {
                    fgSetTryEnd(HBtab, slowPreheader);
                }
                if (HBtab->ebdHndLast == beforeSlowPreheader)
                {
                    fgSetHndEnd(HBtab, slowPreheader);
                }
            }
        }
    }

    // Now we'll clone the blocks of the loop body. These cloned blocks will be the slow path.
    //
    BlockToBlockMap* blockMap = new (getAllocator(CMK_LoopClone)) BlockToBlockMap(getAllocator(CMK_LoopClone));
    BasicBlock*      newPred  = slowPreheader;

    if (cloneLoopsWithEH)
    {
        loop->DuplicateWithEH(&newPred, blockMap, LoopCloneContext::slowPathWeightScaleFactor);
    }
    else
    {
        loop->Duplicate(&newPred, blockMap, LoopCloneContext::slowPathWeightScaleFactor);
    }

    // Scale old blocks to the fast path weight.
    loop->VisitLoopBlocks([=](BasicBlock* block) {
        block->scaleBBWeight(LoopCloneContext::fastPathWeightScaleFactor);
        return BasicBlockVisit::Continue;
    });

    // Perform the static optimizations on the fast path.
    optPerformStaticOptimizations(loop, context DEBUGARG(true));

    // Insert the loop choice conditions. We will create the following structure:
    //
    //      [preheader]
    //      !cond0        -?> slowPreheader
    //      !cond1        -?> slowPreheader
    //      ...
    //      !condn        -?> slowPreheader
    //      fastPreheader --> fastHeader
    //      ...
    //      slowPreheader --> slowHeader
    //

    // If any condition is false, go to slowPreheader (which branches or falls through to header of the slow loop).
    BasicBlock* slowHeader = nullptr;
    bool        foundIt    = blockMap->Lookup(loop->GetHeader(), &slowHeader);
    assert(foundIt && (slowHeader != nullptr));

    // We haven't set the jump target yet
    assert(slowPreheader->KindIs(BBJ_ALWAYS));
    assert(!slowPreheader->HasInitializedTarget());

    {
        FlowEdge* const newEdge = fgAddRefPred(slowHeader, slowPreheader);
        slowPreheader->SetTargetEdge(newEdge);
    }

    JITDUMP("Adding " FMT_BB " -> " FMT_BB "\n", slowPreheader->bbNum, slowHeader->bbNum);

    BasicBlock* condLast = optInsertLoopChoiceConditions(context, loop, slowPreheader, preheader);

    // Now redirect the old preheader to jump to the first new condition that
    // was inserted by the above function.
    assert(preheader->KindIs(BBJ_ALWAYS));

    {
        FlowEdge* const newEdge = fgAddRefPred(preheader->Next(), preheader);
        preheader->SetTargetEdge(newEdge);
    }

    // And make sure we insert a pred link for the final fallthrough into the fast preheader.
    assert(condLast->NextIs(fastPreheader));
    FlowEdge* const falseEdge = fgAddRefPred(fastPreheader, condLast);
    condLast->SetFalseEdge(falseEdge);
    FlowEdge* const trueEdge = condLast->GetTrueEdge();
    falseEdge->setLikelihood(max(0.0, 1.0 - trueEdge->getLikelihood()));
}

//-------------------------------------------------------------------------
//  optIsStackLocalInvariant: Is stack local invariant in loop.
//
//  Arguments:
//      loop   - The loop in which the variable is tested for invariance.
//      lclNum - The local that is tested for invariance in the loop.
//
//  Return Value:
//      Returns true if the variable is loop invariant in loopNum.
//
bool Compiler::optIsStackLocalInvariant(FlowGraphNaturalLoop* loop, unsigned lclNum)
{
    if (lvaVarAddrExposed(lclNum))
    {
        return false;
    }

    // TODO: Cache this invariance information
    if (loop->HasDef(lclNum))
    {
        return false;
    }

    return true;
}

//---------------------------------------------------------------------------------------------------------------
//  optExtractArrIndex: Try to extract the array index from "tree".
//
//  Arguments:
//      tree             the tree to be checked if it is the array [] operation.
//      result           the extracted GT_INDEX_ADDR information is updated in result.
//      lhsNum           for the root level (function is recursive) callers should pass BAD_VAR_NUM.
//      topLevelIsFinal  OUT: set to `true` if see a non-TYP_REF element type array.
//
//  Return Value:
//      Returns true if array index can be extracted, else, return false. See assumption about
//      what will be extracted. The "result" variable's rank parameter is advanced for every
//      dimension of [] encountered.
//
//  Operation:
//      Given a "tree" extract the GT_INDEX_ADDR node in "result" as ArrIndex. In morph
//      we have converted a GT_INDEX_ADDR tree into a scaled index base offset expression.
//      However, we don't actually bother to parse the morphed tree. All we care about is
//      the bounds check node: it contains the array base and element index. The other side
//      of the COMMA node can vary between array of primitive type and array of struct. There's
//      no need to parse that, as the array bounds check contains the only thing we care about.
//      In particular, we are trying to find bounds checks to remove, so only looking at the bounds
//      check makes sense. We could verify that the bounds check is against the same array base/index
//      but it isn't necessary.
//
//  Assumption:
//      The method extracts only if the array base and indices are GT_LCL_VAR.
//
//  TODO-CQ: CLONE: After morph make sure this method extracts values before morph.
//
//  Example tree to pattern match:
//
// *  COMMA     int
// +--*  BOUNDS_CHECK_Rng void
// |  +--*  LCL_VAR   int    V02 loc1
// |  \--*  ARR_LENGTH int
// |     \--*  LCL_VAR   ref    V00 arg0
// \--*  IND       int
//    \--*  ADD       byref
//       +--*  LCL_VAR   ref    V00 arg0
//       \--*  ADD       long
//          +--*  LSH       long
//          |  +--*  CAST      long <- int
//          |  |  \--*  LCL_VAR   int    V02 loc1
//          |  \--*  CNS_INT   long   2
//          \--*  CNS_INT   long   16 Fseq[#FirstElem]
//
// Note that byte arrays don't require the LSH to scale the index, so look like this:
//
// *  COMMA     ubyte
// +--*  BOUNDS_CHECK_Rng void
// |  +--*  LCL_VAR   int    V03 loc2
// |  \--*  ARR_LENGTH int
// |     \--*  LCL_VAR   ref    V00 arg0
// \--*  IND       ubyte
//    \--*  ADD       byref
//       +--*  LCL_VAR   ref    V00 arg0
//       \--*  ADD       long
//          +--*  CAST      long <- int
//          |  \--*  LCL_VAR   int    V03 loc2
//          \--*  CNS_INT   long   16 Fseq[#FirstElem]
//
// The COMMA op2 expression is the array index expression (or SIMD/Span expression). If we've got
// a "LCL_VAR int" index and "ARR_LENGTH(LCL_VAR ref)", that's good enough for us: we'll assume
// op2 is an array index expression. We don't need to match it just to ensure the index var is
// used as an index expression, or array base var is used as the array base. This saves us from parsing
// all the forms that morph can create, especially for arrays of structs.
//
bool Compiler::optExtractArrIndex(GenTree* tree, ArrIndex* result, unsigned lhsNum, bool* topLevelIsFinal)
{
    if (!tree->OperIs(GT_COMMA))
    {
        return false;
    }
    GenTree* before = tree->gtGetOp1();
    if (!before->OperIs(GT_BOUNDS_CHECK))
    {
        return false;
    }
    GenTreeBoundsChk* arrBndsChk = before->AsBoundsChk();
    if (arrBndsChk->GetIndex()->gtOper != GT_LCL_VAR)
    {
        return false;
    }

    // For span we may see the array length is a local var or local field or constant.
    // We won't try and extract those.
    if (arrBndsChk->GetArrayLength()->OperIs(GT_LCL_VAR, GT_LCL_FLD, GT_CNS_INT))
    {
        return false;
    }
    if (arrBndsChk->GetArrayLength()->gtGetOp1()->gtOper != GT_LCL_VAR)
    {
        return false;
    }
    unsigned arrLcl = arrBndsChk->GetArrayLength()->gtGetOp1()->AsLclVarCommon()->GetLclNum();
    if (lhsNum != BAD_VAR_NUM && arrLcl != lhsNum)
    {
        return false;
    }

    unsigned indLcl = arrBndsChk->GetIndex()->AsLclVarCommon()->GetLclNum();

    // The index may be a narrowed use of a wider local; the guards recreate the full local.
    if (!genActualTypeIsInt(lvaGetDesc(indLcl)))
    {
        return false;
    }

    if (lhsNum == BAD_VAR_NUM)
    {
        result->arrLcl  = arrLcl;
        result->arrType = arrBndsChk->GetArrayLength()->gtGetOp1()->TypeGet();
    }
    result->indLcls.Push(indLcl);
    result->bndsChks.Push(tree);
    result->useBlock = compCurBB;
    result->rank++;

    // If the array element type (saved from the GT_INDEX_ADDR node during morphing) is anything but
    // TYP_REF, then it must the final level of jagged array.
    assert(arrBndsChk->gtInxType != TYP_VOID);
    *topLevelIsFinal = (arrBndsChk->gtInxType != TYP_REF);

    return true;
}

//---------------------------------------------------------------------------------------------------------------
//  optExtractMdArrayPerDimBndsChk: Try to extract a multi-dimensional per-dim bounds check from "tree".
//
//  fgMorphArrayOps lowers a GT_ARR_ELEM into per-dim BOUNDS_CHECK trees with a shape:
//
//    COMMA
//      STORE_LCL_VAR  effIdx
//        SUB                                <-- effective index = idx - lower bound
//          <origIdx>
//          MDARR_LOWER_BOUND (arr, dim, rank)
//      COMMA
//        BOUNDS_CHECK
//          LCL_VAR        effIdx
//          MDARR_LENGTH   (arr, dim, rank)
//        LCL_VAR          effIdx           <-- COMMA-value used in linearized address
//
//  This routine matches that exact shape and returns the array local, the original
//  index local, and which dimension's check this is. Only LCL_VAR forms are accepted
//  for the array reference, original index, and effIdx.
//
//  Arguments:
//      tree     - candidate outer COMMA
//      arrLcl   - [out] MD array local
//      origIdx  - [out] original (pre-lower-bound) index local (loop iter var candidate)
//      dim      - [out] dimension this bounds check covers
//      rank     - [out] total rank of the MD array
//
//  Return Value:
//      True on a match; false otherwise.
//
bool Compiler::optExtractMdArrayPerDimBndsChk(
    GenTree* tree, unsigned* arrLcl, unsigned* origIdx, unsigned* dim, unsigned* rank)
{
    if (!tree->OperIs(GT_COMMA))
    {
        return false;
    }
    GenTree* outerOp1 = tree->gtGetOp1();
    GenTree* outerOp2 = tree->gtGetOp2();
    if (!outerOp1->OperIs(GT_STORE_LCL_VAR) || !outerOp2->OperIs(GT_COMMA))
    {
        return false;
    }

    GenTreeLclVar* effIdxStore = outerOp1->AsLclVar();
    GenTree*       storeRhs    = effIdxStore->Data();
    if (!storeRhs->OperIs(GT_SUB))
    {
        return false;
    }

    GenTree* origIdxNode = storeRhs->gtGetOp1();
    GenTree* lowerBound  = storeRhs->gtGetOp2();
    if (!origIdxNode->OperIs(GT_LCL_VAR) || !lowerBound->OperIs(GT_MDARR_LOWER_BOUND))
    {
        return false;
    }

    GenTreeMDArr* lbMD     = lowerBound->AsMDArr();
    GenTree*      lbArrRef = lbMD->ArrRef();
    if (!lbArrRef->OperIs(GT_LCL_VAR))
    {
        return false;
    }

    GenTree* innerBndsComma = outerOp2;
    GenTree* bndsChk        = innerBndsComma->gtGetOp1();
    GenTree* effIdxUse      = innerBndsComma->gtGetOp2();
    if (!bndsChk->OperIs(GT_BOUNDS_CHECK) || !effIdxUse->OperIs(GT_LCL_VAR))
    {
        return false;
    }
    if (effIdxUse->AsLclVar()->GetLclNum() != effIdxStore->GetLclNum())
    {
        return false;
    }

    GenTreeBoundsChk* bchk = bndsChk->AsBoundsChk();
    GenTree*          idx  = bchk->GetIndex();
    GenTree*          len  = bchk->GetArrayLength();
    if (!idx->OperIs(GT_LCL_VAR) || (idx->AsLclVar()->GetLclNum() != effIdxStore->GetLclNum()))
    {
        return false;
    }
    if (!len->OperIs(GT_MDARR_LENGTH))
    {
        return false;
    }

    GenTreeMDArr* lenMD     = len->AsMDArr();
    GenTree*      lenArrRef = lenMD->ArrRef();
    if (!lenArrRef->OperIs(GT_LCL_VAR))
    {
        return false;
    }

    // Length and lower-bound must reference the same array and dimension.
    if ((lenArrRef->AsLclVar()->GetLclNum() != lbArrRef->AsLclVar()->GetLclNum()) || (lenMD->Dim() != lbMD->Dim()) ||
        (lenMD->Rank() != lbMD->Rank()))
    {
        return false;
    }

    *arrLcl  = lenArrRef->AsLclVar()->GetLclNum();
    *origIdx = origIdxNode->AsLclVar()->GetLclNum();
    *dim     = lenMD->Dim();
    *rank    = lenMD->Rank();
    return true;
}

//---------------------------------------------------------------------------------------------------------------
//  optExtractSpanIndex: Try to extract the Span element access from "tree".
//
//  Arguments:
//      tree   - the tree to be checked if it is the Span [] operation.
//      result - the extracted information is updated in result.
//
//  Return Value:
//      Returns true if Span index can be extracted, else, return false.
//
//  Notes:
//      The way loop cloning works for Span is that we don't actually know (or care)
//      if it's a Span or an array, we just extract index and length locals out
///     of the GT_BOUNDS_CHECK node. The fact that the length is a local var
///     allows us to not worry about array/span dereferencing.
//
bool Compiler::optExtractSpanIndex(GenTree* tree, SpanIndex* result)
{
    // Bounds checks are almost always wrapped in a comma node
    // and are the first operand.
    if (!tree->OperIs(GT_COMMA) || !tree->gtGetOp1()->OperIs(GT_BOUNDS_CHECK))
    {
        return false;
    }

    GenTreeBoundsChk* arrBndsChk = tree->gtGetOp1()->AsBoundsChk();
    if (!arrBndsChk->GetIndex()->OperIs(GT_LCL_VAR) || !arrBndsChk->GetArrayLength()->OperIs(GT_LCL_VAR))
    {
        return false;
    }

    unsigned indLcl = arrBndsChk->GetIndex()->AsLclVarCommon()->GetLclNum();
    if (!genActualTypeIsInt(lvaGetDesc(indLcl)))
    {
        return false;
    }

    result->lenLcl   = arrBndsChk->GetArrayLength()->AsLclVarCommon()->GetLclNum();
    result->indLcl   = indLcl;
    result->bndsChk  = tree;
    result->useBlock = compCurBB;
    return true;
}

//---------------------------------------------------------------------------------------------------------------
//  optReconstructArrIndexHelp: Helper function for optReconstructArrIndex. See that function for more details.
//
//  Arguments:
//      tree             the tree to be checked if it is an array [][][] operation.
//      result           OUT: the extracted GT_INDEX_ADDR information.
//      lhsNum           var number of array object we're looking for.
//      topLevelIsFinal  OUT: set to `true` if we reached a non-TYP_REF element type array.
//
//  Return Value:
//      Returns true if array index can be extracted, else, return false. "rank" field in
//      "result" contains the array access depth. The "indLcls" field contains the indices.
//
bool Compiler::optReconstructArrIndexHelp(GenTree* tree, ArrIndex* result, unsigned lhsNum, bool* topLevelIsFinal)
{
    // If we can extract "tree" (which is a top level comma) return.
    if (optExtractArrIndex(tree, result, lhsNum, topLevelIsFinal))
    {
        return true;
    }
    // We have a comma (check if array base expr is computed in "before"), descend further.
    else if (tree->OperIs(GT_COMMA))
    {
        GenTree* before = tree->gtGetOp1();

        // "before" should evaluate an array base for the "after" indexing.
        if (!before->OperIs(GT_STORE_LCL_VAR) ||
            !optReconstructArrIndexHelp(before->AsLclVar()->Data(), result, lhsNum, topLevelIsFinal))
        {
            return false;
        }

        // If rhs represents an array of elements other than arrays (e.g., an array of structs),
        // then we can't go any farther.
        if (*topLevelIsFinal)
        {
            return false;
        }

        unsigned lclNum = before->AsLclVar()->GetLclNum();
        GenTree* after  = tree->gtGetOp2();
        // Pass the "lclNum", so we can verify if indeed it is used as the array base.
        return optExtractArrIndex(after, result, lclNum, topLevelIsFinal);
    }
    return false;
}

//---------------------------------------------------------------------------------------------------------------
//  optReconstructArrIndex: Reconstruct array index from a post-morph tree.
//
//  Arguments:
//      tree        the tree to be checked if it is an array [][][] operation.
//      result      OUT: the extracted GT_INDEX_ADDR information.
//
//  Return Value:
//      Returns true if array index can be extracted, else, return false. "rank" field in
//      "result" contains the array access depth. The "indLcls" field contains the indices.
//
//  Operation:
//      Recursively look for a list of array indices. For example, if the tree is
//          V03 = (V05 = V00[V01]), V05[V02]
//      that corresponds to access of V00[V01][V02]. The return value would then be:
//      ArrIndex result { arrLcl: V00, indLcls: [V01, V02], rank: 2 }
//
//      Note that the array expression is implied by the array bounds check under the COMMA, and the array bounds
//      checks is what is parsed from the morphed tree; the array addressing expression is not parsed.
//      However, the array bounds checks are not quite sufficient because of the way "morph" alters the trees.
//      Specifically, we normally see a COMMA node with a LHS of the morphed array INDEX_ADDR expression and RHS
//      of the bounds check. E.g., for int[][], a[i][j] we have a pre-morph tree:
//
// \--*  IND       int
//    \--*  INDEX_ADDR byref int[]
//       +--*  IND       ref
//       |  \--*  INDEX_ADDR byref ref[]
//       |     +--*  LCL_VAR   ref    V00 arg0
//       |     \--*  LCL_VAR   int    V01 arg1
//       \--*  LCL_VAR   int    V02 arg2
//
//      and post-morph tree:
//
// \--*  COMMA     int
//    +--*  STORE_LCL_VAR   ref    V04 tmp1
//    |  \--*  COMMA     ref
//    |     +--*  BOUNDS_CHECK_Rng void
//    |     |  +--*  LCL_VAR   int    V01 arg1
//    |     |  \--*  ARR_LENGTH int
//    |     |     \--*  LCL_VAR   ref    V00 arg0
//    |     \--*  IND       ref
//    |        \--*  ARR_ADDR  byref ref[]
//    |           \--*  ADD       byref
//    |              +--*  LCL_VAR   ref    V00 arg0
//    |              \--*  ADD       long
//    |                 +--*  LSH       long
//    |                 |  +--*  CAST      long <- uint
//    |                 |  |  \--*  LCL_VAR   int    V01 arg1
//    |                 |  \--*  CNS_INT   long   3
//    |                 \--*  CNS_INT   long   16
//    \--*  COMMA     int
//       +--*  BOUNDS_CHECK_Rng void
//       |  +--*  LCL_VAR   int    V02 arg2
//       |  \--*  ARR_LENGTH int
//       |     \--*  LCL_VAR   ref    V04 tmp1
//       \--*  IND       int
//          \--*  ARR_ADDR  byref int[]
//             \--*  ADD       byref
//                +--*  LCL_VAR   ref    V04 tmp1
//                \--*  ADD       long
//                   +--*  LSH       long
//                   |  +--*  CAST      long <- uint
//                   |  |  \--*  LCL_VAR   int    V02 arg2
//                   |  \--*  CNS_INT   long   2
//                   \--*  CNS_INT   long   16
//
//      However, for an array of structs that contains an array field, e.g. ValueTuple<int[], int>[], expression
//      a[i].Item1[j],
//
// \--*  IND       int
//    \--*  INDEX_ADDR byref int[]
//       +--*  FIELD     ref    Item1
//       |  \--*  INDEX_ADDR byref System.ValueTuple`2[System.Int32[],System.Int32][]
//       |     +--*  LCL_VAR   ref    V00 arg0
//       |     \--*  LCL_VAR   int    V01 arg1
//       \--*  LCL_VAR   int    V02 arg2
//
//      Morph "hoists" the bounds check above the struct field access:
//
// \--*  COMMA     int
//    +--*  STORE_LCL_VAR   ref    V04 tmp1
//    |  \--*  COMMA     ref
//    |     +--*  BOUNDS_CHECK_Rng void
//    |     |  +--*  LCL_VAR   int    V01 arg1
//    |     |  \--*  ARR_LENGTH int
//    |     |     \--*  LCL_VAR   ref    V00 arg0
//    |     \--*  IND       ref
//    |        \--*  ARR_ADDR  byref System.ValueTuple`2[System.Int32[],System.Int32][] Zero Fseq[Item1]
//    |           \--*  ADD       byref
//    |              +--*  LCL_VAR   ref    V00 arg0
//    |              \--*  ADD       long
//    |                 +--*  LSH       long
//    |                 |  +--*  CAST      long <- uint
//    |                 |  |  \--*  LCL_VAR   int    V01 arg1
//    |                 |  \--*  CNS_INT   long   4
//    |                 \--*  CNS_INT   long   16
//    \--*  COMMA     int
//       +--*  BOUNDS_CHECK_Rng void
//       |  +--*  LCL_VAR   int    V02 arg2
//       |  \--*  ARR_LENGTH int
//       |     \--*  LCL_VAR   ref    V04 tmp1
//       \--*  IND       int
//          \--*  ARR_ADDR  byref int[]
//             \--*  ADD       byref
//                +--*  LCL_VAR   ref    V04 tmp1
//                \--*  ADD       long
//                   +--*  LSH       long
//                   |  +--*  CAST      long <- uint
//                   |  |  \--*  LCL_VAR   int    V02 arg2
//                   |  \--*  CNS_INT   long   2
//                   \--*  CNS_INT   long   16
//
//      This should not be parsed as a jagged array (e.g., a[i][j]). To ensure that it is not, the type of the
//      GT_INDEX_ADDR node is stashed in the GT_BOUNDS_CHECK node during morph. If we see a bounds check node
//      where the GT_INDEX_ADDR was not TYP_REF, then it must be the outermost jagged array level. E.g., if it is
//      TYP_STRUCT, then we have an array of structs, and any further bounds checks must be of one of its fields.
//
//      It would be much better if we didn't need to parse these trees at all, and did all this work pre-morph.
//
//  Assumption:
//      The method extracts only if the array base and indices are GT_LCL_VAR.
//
bool Compiler::optReconstructArrIndex(GenTree* tree, ArrIndex* result)
{
    bool topLevelIsFinal = false;
    return optReconstructArrIndexHelp(tree, result, BAD_VAR_NUM, &topLevelIsFinal);
}

//----------------------------------------------------------------------------------------------
//  optCanOptimizeByLoopCloning: Check if the tree can be optimized by loop cloning and if so,
//      identify as potential candidate and update the loop context.
//
//  Arguments:
//      tree         The tree encountered during the tree walk.
//      info         Supplies information about the current block or stmt in which the tree is.
//                   Also supplies the "context" pointer for updating with loop cloning
//                   candidates. Also supplies loopNum.
//
//  Operation:
//      If array index can be reconstructed, check if the iteration var of the loop matches the
//      array index var in some dimension. Also ensure other index vars before the identified
//      dimension are loop invariant.
//
//      If the loop has invariant type tests, check if they will succeed often enough that
//      they should inspire cloning (on their own, or in conjunction with array bounds checks).
//
//  Return Value:
//      Skip sub trees if the optimization candidate is identified or else continue walking
//
Compiler::fgWalkResult Compiler::optCanOptimizeByLoopCloning(GenTree* tree, LoopCloneVisitorInfo* info)
{
    // Check for a multi-dimensional per-dim bounds check, after fgMorphArrayOps
    // has lowered GT_ARR_ELEM into:
    //   COMMA(STORE_LCL_VAR(effIdx, SUB(origIdx, MDARR_LOWER_BOUND(arr, dim, rank))),
    //         COMMA(BOUNDS_CHECK(effIdx, MDARR_LENGTH(arr, dim, rank)), LCL_VAR effIdx))
    if (info->cloneForArrayBounds && tree->OperIs(GT_COMMA))
    {
        unsigned mdArrLcl  = BAD_VAR_NUM;
        unsigned mdOrigIdx = BAD_VAR_NUM;
        unsigned mdDim     = 0;
        unsigned mdRank    = 0;
        if (optExtractMdArrayPerDimBndsChk(tree, &mdArrLcl, &mdOrigIdx, &mdDim, &mdRank))
        {
            NaturalLoopIterInfo* iterInfo = info->context->GetLoopIterInfo(info->loop->GetIndex());
            if ((iterInfo != nullptr) && (iterInfo->IterVar == mdOrigIdx) &&
                optIsStackLocalInvariant(info->loop, mdArrLcl))
            {
                JITDUMP("Loop " FMT_LP " can be cloned for MD ArrIndex V%02u[..., V%02u, ...] dim %u of rank %u\n",
                        info->loop->GetIndex(), mdArrLcl, mdOrigIdx, mdDim, mdRank);
                info->context->EnsureLoopOptInfo(info->loop->GetIndex())
                    ->Push(new (this, CMK_LoopOpt)
                               LcMdArrayOptInfo(mdArrLcl, mdDim, mdRank, tree, compCurBB, info->stmt));
            }
            else if (iterInfo != nullptr)
            {
                JITDUMP("MD ArrIndex V%02u dim %u: orig index V%02u %s iter V%02u\n", mdArrLcl, mdDim, mdOrigIdx,
                        (iterInfo->IterVar == mdOrigIdx) ? "matches but arr not invariant" : "doesn't match",
                        iterInfo->IterVar);
            }
            return WALK_SKIP_SUBTREES;
        }
    }

    ArrIndex arrIndex(getAllocator(CMK_LoopClone));

    // Check if array index can be optimized.
    //
    if (info->cloneForArrayBounds && optReconstructArrIndex(tree, &arrIndex))
    {
        assert(tree->OperIs(GT_COMMA));

#ifdef DEBUG
        if (verbose)
        {
            printf("Found ArrIndex at " FMT_BB " " FMT_STMT " tree ", arrIndex.useBlock->bbNum, info->stmt->GetID());
            printTreeID(tree);
            printf(" which is equivalent to: ");
            arrIndex.Print();
            printf(", bounds check nodes: ");
            arrIndex.PrintBoundsCheckNodes();
            printf("\n");
        }
#endif

        // Check that the array object local variable is invariant within the loop body.
        if (!optIsStackLocalInvariant(info->loop, arrIndex.arrLcl))
        {
            JITDUMP("V%02d is not loop invariant\n", arrIndex.arrLcl);
            return WALK_SKIP_SUBTREES;
        }

        NaturalLoopIterInfo* iterInfo = info->context->GetLoopIterInfo(info->loop->GetIndex());

        // Walk the dimensions and see if iterVar of the loop is used as index.
        for (unsigned dim = 0; dim < arrIndex.rank; ++dim)
        {
            // Is index variable also used as the loop iter var?
            if (arrIndex.indLcls[dim] == iterInfo->IterVar)
            {
                // Check the previous indices are all loop invariant.
                for (unsigned dim2 = 0; dim2 < dim; ++dim2)
                {
                    if (!optIsStackLocalInvariant(info->loop, arrIndex.indLcls[dim2]))
                    {
                        JITDUMP("V%02d is assigned in loop\n", arrIndex.indLcls[dim2]);
                        return WALK_SKIP_SUBTREES;
                    }
                }
#ifdef DEBUG
                if (verbose)
                {
                    printf("Loop " FMT_LP " can be cloned for ArrIndex ", info->loop->GetIndex());
                    arrIndex.Print();
                    printf(" on dim %d\n", dim);
                }
#endif
                // Update the loop context.
                info->context->EnsureLoopOptInfo(info->loop->GetIndex())
                    ->Push(new (this, CMK_LoopOpt) LcJaggedArrayOptInfo(arrIndex, dim, info->stmt));
            }
            else
            {
                JITDUMP("Induction V%02d is not used as index on dim %d\n", iterInfo->IterVar, dim);
            }
        }
        return WALK_SKIP_SUBTREES;
    }

    SpanIndex spanIndex = SpanIndex();
    if (info->cloneForArrayBounds && optExtractSpanIndex(tree, &spanIndex))
    {
        // Check that the span's length local variable is invariant within the loop body.
        if (!optIsStackLocalInvariant(info->loop, spanIndex.lenLcl))
        {
            JITDUMP("Span.Length V%02d is not loop invariant\n", spanIndex.lenLcl);
            return WALK_SKIP_SUBTREES;
        }

        unsigned iterVar = info->context->GetLoopIterInfo(info->loop->GetIndex())->IterVar;
        if (spanIndex.indLcl == iterVar)
        {
            // Update the loop context.
            info->context->EnsureLoopOptInfo(info->loop->GetIndex())
                ->Push(new (this, CMK_LoopOpt) LcSpanOptInfo(spanIndex, info->stmt));
        }
        else
        {
            JITDUMP("Induction V%02d is not used as index\n", iterVar);
        }
        return WALK_SKIP_SUBTREES;
    }

    if (info->cloneForGDVTests && tree->OperIs(GT_JTRUE))
    {
        JITDUMP("...GDV considering [%06u]\n", dspTreeID(tree));
        assert(info->stmt->GetRootNode() == tree);
        // Look for invariant type/method address tests.
        //
        GenTree* const relop = tree->AsOp()->gtGetOp1();

        // Must be an equality comparison of some kind.
        //
        if (!relop->OperIs(GT_EQ, GT_NE))
        {
            return WALK_CONTINUE;
        }

        GenTree* relopOp1 = relop->AsOp()->gtGetOp1();
        GenTree* relopOp2 = relop->AsOp()->gtGetOp2();

        // One side or the other must be an indir and the other must be loop
        // invariant. Currently, we'll just look for a constant or indir of a
        // constant. Start out by normalizing it to the right.
        //
        if (optIsHandleOrIndirOfHandle(relopOp1, GTF_ICON_CLASS_HDL) ||
            optIsHandleOrIndirOfHandle(relopOp1, GTF_ICON_FTN_ADDR))
        {
            std::swap(relopOp1, relopOp2);
        }

        if (!relopOp1->OperIs(GT_IND) || !relopOp1->TypeIs(TYP_I_IMPL, TYP_REF, TYP_BYREF))
        {
            return WALK_CONTINUE;
        }

        GenTreeIndir* indir     = relopOp1->AsIndir();
        GenTree*      indirAddr = indir->Addr();

        if (relopOp2->IsIconHandle(GTF_ICON_CLASS_HDL))
        {
            // The indir addr must be loop invariant TYP_REF local
            //

            if (!indirAddr->TypeIs(TYP_REF))
            {
                return WALK_CONTINUE;
            }

            if (!indirAddr->OperIs(GT_LCL_VAR))
            {
                return WALK_CONTINUE;
            }

            GenTreeLclVarCommon* const indirAddrLcl = indirAddr->AsLclVarCommon();
            const unsigned             lclNum       = indirAddrLcl->GetLclNum();

            JITDUMP("... right form for type test with local V%02u\n", lclNum);

            if (!optIsStackLocalInvariant(info->loop, lclNum))
            {
                JITDUMP("... but not invariant\n");
                return WALK_CONTINUE;
            }

            // Looks like we found an invariant type test.
            //
            JITDUMP("Loop " FMT_LP " has invariant type test [%06u] on V%02u\n", info->loop->GetIndex(),
                    dspTreeID(tree), lclNum);

            if (optCheckLoopCloningGDVTestProfitable(relop->AsOp(), info))
            {
                // Update the loop context.
                //
                assert(relopOp2->IsIconHandle(GTF_ICON_CLASS_HDL));
                CORINFO_CLASS_HANDLE clsHnd = (CORINFO_CLASS_HANDLE)relopOp2->AsIntConCommon()->IconValue();

                assert(compCurBB->lastStmt() == info->stmt);
                info->context->EnsureLoopOptInfo(info->loop->GetIndex())
                    ->Push(new (this, CMK_LoopOpt) LcTypeTestOptInfo(compCurBB, info->stmt, indir, lclNum, clsHnd));
            }
        }
        else if (optIsHandleOrIndirOfHandle(relopOp2, GTF_ICON_FTN_ADDR))
        {
            //  ▌  JTRUE     void
            //  └──▌  NE        int
            //     ├──▌  CNS_INT(h) long   0x7ffdb1fa4a08 ftn
            //     └──▌  IND       long
            //        └──▌  ADD       byref  <- Matching this tree
            //           ├──▌  LCL_VAR   ref    V00 arg0
            //           └──▌  CNS_INT   long   24

            // We expect indirections of the 'target' fields. Currently we
            // support only the simple cases (one target address, i.e. no
            // shuffle thunk/unboxing stubs).

            ssize_t offset = 0;
            if (indirAddr->OperIs(GT_ADD))
            {
                if (!indirAddr->gtGetOp2()->IsCnsIntOrI() || !indirAddr->gtGetOp2()->TypeIs(TYP_I_IMPL) ||
                    indirAddr->gtGetOp2()->IsIconHandle())
                {
                    return WALK_CONTINUE;
                }

                offset    = indirAddr->gtGetOp2()->AsIntConCommon()->IconValue();
                indirAddr = indirAddr->gtGetOp1();
            }

            if (!indirAddr->TypeIs(TYP_REF))
            {
                return WALK_CONTINUE;
            }

            if (!indirAddr->OperIs(GT_LCL_VAR))
            {
                return WALK_CONTINUE;
            }

            if (offset != static_cast<ssize_t>(eeGetEEInfo()->offsetOfDelegateFirstTarget))
            {
                return WALK_CONTINUE;
            }

            unsigned lclNum = indirAddr->AsLclVarCommon()->GetLclNum();

            JITDUMP("... right form for method address test with local V%02u\n", lclNum);

            LclVarDsc* dsc = lvaGetDesc(lclNum);
            if (dsc->lvClassHnd == NO_CLASS_HANDLE)
            {
                JITDUMP("... but no class handle available for local\n");
                return WALK_CONTINUE;
            }

            unsigned attribs = this->info.compCompHnd->getClassAttribs(dsc->lvClassHnd);
            if ((attribs & CORINFO_FLG_DELEGATE) == 0)
            {
                JITDUMP("... but not a delegate instance\n");
                return WALK_CONTINUE;
            }

            if (!optIsStackLocalInvariant(info->loop, lclNum))
            {
                JITDUMP("... but not invariant\n");
                return WALK_CONTINUE;
            }

            JITDUMP("Loop " FMT_LP " has invariant method address test [%06u] on V%02u\n", info->loop->GetIndex(),
                    dspTreeID(tree), lclNum);

            if (optCheckLoopCloningGDVTestProfitable(relop->AsOp(), info))
            {
                // Update the loop context.
                //
                GenTreeIntCon* iconHandle =
                    relopOp2->IsIconHandle() ? relopOp2->AsIntCon() : relopOp2->AsIndir()->Addr()->AsIntCon();
                assert(iconHandle->IsIconHandle(GTF_ICON_FTN_ADDR));
                assert(compCurBB->lastStmt() == info->stmt);
                LcMethodAddrTestOptInfo* optInfo = new (this, CMK_LoopOpt)
                    LcMethodAddrTestOptInfo(compCurBB, info->stmt, indir, lclNum, (void*)iconHandle->IconValue(),
                                            relopOp2 != iconHandle DEBUG_ARG(
                                                            (CORINFO_METHOD_HANDLE)iconHandle->GetTargetHandle()));
                info->context->EnsureLoopOptInfo(info->loop->GetIndex())->Push(optInfo);
            }
        }
    }

    return WALK_CONTINUE;
}

//----------------------------------------------------------------------------
// optIsHandleOrIndirOfHandle:
//   Check if a tree is a specified handle type or indirection of that handle type.
//
// Arguments:
//      tree       - the tree
//      handleType - the type of handle to check for
//
// Returns:
//   True if the tree is such a handle.
//
bool Compiler::optIsHandleOrIndirOfHandle(GenTree* tree, GenTreeFlags handleType)
{
    return tree->OperIs(GT_IND) ? tree->AsIndir()->Addr()->IsIconHandle(handleType) : tree->IsIconHandle(handleType);
}

//----------------------------------------------------------------------------
// optCheckLoopCloningGDVTestProfitable:
//   Check heuristically if doing loop cloning for a GDV test is profitable.
//
// Arguments:
//      guard - the GDV test
//      info  - info for the cloning we are doing
//
// Returns:
//   True if cloning is considered profitable.
//
bool Compiler::optCheckLoopCloningGDVTestProfitable(GenTreeOp* guard, LoopCloneVisitorInfo* info)
{
    JITDUMP("Checking whether cloning is profitable ...\n");
    // We only want GDV tests to inspire cloning if
    //
    // (1) we have profile data
    // (2) the loop iterates frequently each time the method is called
    // (3) the test is frequently hit during the loop iteration
    // (4) the test is biased and highly likely to succeed
    //
    FlowGraphNaturalLoop* loop              = info->loop;
    BasicBlock* const     typeTestBlock     = compCurBB;
    double const          loopFrequency     = 0.50;
    double const          typeTestFrequency = 0.50;
    double const          typeTestBias      = 0.05;

    // Check for (1)
    //
    if (!loop->GetHeader()->hasProfileWeight() || !typeTestBlock->hasProfileWeight())
    {
        JITDUMP("  No; loop does not have profile data.\n");
        return WALK_CONTINUE;
    }

    // Check for (2)
    //
    if (loop->GetHeader()->getBBWeight(this) < (loopFrequency * BB_UNITY_WEIGHT))
    {
        JITDUMP("  No; loop does not iterate often enough.\n");
        return WALK_CONTINUE;
    }

    // Check for (3)
    //
    if (typeTestBlock->bbWeight < (typeTestFrequency * loop->GetHeader()->bbWeight))
    {
        JITDUMP("  No; guard does not execute often enough within the loop.\n");
        return WALK_CONTINUE;
    }

    // Check for (4)
    //
    BasicBlock* const hotSuccessor =
        guard->OperIs(GT_EQ) ? typeTestBlock->GetTrueTarget() : typeTestBlock->GetFalseTarget();
    BasicBlock* const coldSuccessor =
        guard->OperIs(GT_EQ) ? typeTestBlock->GetFalseTarget() : typeTestBlock->GetTrueTarget();

    if (!hotSuccessor->hasProfileWeight() || !coldSuccessor->hasProfileWeight())
    {
        JITDUMP("  No; guard successor blocks were not profiled.\n");
        return WALK_CONTINUE;
    }

    if (hotSuccessor->bbWeight == BB_ZERO_WEIGHT)
    {
        JITDUMP("  No; guard hot successor block " FMT_BB " is rarely run.\n", hotSuccessor->bbNum);
        return WALK_CONTINUE;
    }

    if (coldSuccessor->bbWeight > BB_ZERO_WEIGHT)
    {
        const weight_t bias = coldSuccessor->bbWeight / (hotSuccessor->bbWeight + coldSuccessor->bbWeight);

        if (bias > typeTestBias)
        {
            JITDUMP("  No; guard not sufficiently biased: failure likelihood is " FMT_WT " > " FMT_WT "\n", bias,
                    typeTestBias);
            return WALK_CONTINUE;
        }
    }

    JITDUMP("  Yes\n");
    return true;
}

class LoopCloneVisitor final : public GenTreeVisitor<LoopCloneVisitor>
{
    Compiler::LoopCloneVisitorInfo* m_info;

public:
    enum
    {
        DoPreOrder        = true,
        UseExecutionOrder = true,
    };

    LoopCloneVisitor(Compiler* compiler, Compiler::LoopCloneVisitorInfo* info)
        : GenTreeVisitor<LoopCloneVisitor>(compiler)
        , m_info(info)
    {
    }

    fgWalkResult PreOrderVisit(GenTree** use, GenTree* user)
    {
        return m_compiler->optCanOptimizeByLoopCloning(*use, m_info);
    }
};

//------------------------------------------------------------------------
// optIdentifyLoopOptInfo: Identify loop optimization candidates.
// Also, check if the loop is suitable for the optimizations performed.
//
// Arguments:
//     loop    -  Loop being analyzed
//     context -  data structure where all loop cloning candidates will be updated.
//
// Return Value:
//     If the loop is not suitable for the optimizations, return false - context
//     should not contain any optimization candidate for the loop if false.
//     Else return true.
//
// Operation:
//      Check if the loop is well formed for this optimization and identify the
//      optimization candidates and update the "context" parameter with all the
//      contextual information necessary to perform the optimization later.
//
bool Compiler::optIdentifyLoopOptInfo(FlowGraphNaturalLoop* loop, LoopCloneContext* context)
{
    NaturalLoopIterInfo* iterInfo = context->GetLoopIterInfo(loop->GetIndex());
    const bool           canCloneForArrayBounds =
        ((optMethodFlags & (OMF_HAS_ARRAYREF | OMF_HAS_MDARRAYREF)) != 0) && (iterInfo != nullptr);
    const bool canCloneForTypeTests = ((optMethodFlags & OMF_HAS_GUARDEDDEVIRT) != 0);

    if (!canCloneForArrayBounds && !canCloneForTypeTests)
    {
        JITDUMP("Not checking loop " FMT_LP " -- no array bounds or type tests in this method\n", loop->GetIndex());
        return false;
    }

    bool shouldCloneForArrayBounds = canCloneForArrayBounds;
    bool shouldCloneForGdvTests    = canCloneForTypeTests;

#ifdef DEBUG
    shouldCloneForGdvTests &= JitConfig.JitCloneLoopsWithGdvTests() != 0;
#endif

    JITDUMP("Checking loop " FMT_LP " for optimization candidates%s%s\n", loop->GetIndex(),
            shouldCloneForArrayBounds ? " (array bounds)" : "", shouldCloneForGdvTests ? " (GDV tests)" : "");

    LoopCloneVisitorInfo info(context, loop, nullptr, shouldCloneForArrayBounds, shouldCloneForGdvTests);
    LoopCloneVisitor     visitor(this, &info);

    loop->VisitLoopBlocksReversePostOrder([=, &info, &visitor](BasicBlock* block) {
        compCurBB = block;
        for (Statement* const stmt : block->Statements())
        {
            info.stmt = stmt;
            visitor.WalkTree(stmt->GetRootNodePointer(), nullptr);
        }

        return BasicBlockVisit::Continue;
    });

    return true;
}

//------------------------------------------------------------------------------
// optObtainLoopCloningOpts: Identify optimization candidates and update
//      the "context" for array optimizations.
//
// Arguments:
//     context     -  data structure where all loop cloning info is kept. The
//                    optInfo fields of the context are updated with the
//                    identified optimization candidates.
//
// Returns:
//   true if there are any clonable loops.
//
bool Compiler::optObtainLoopCloningOpts(LoopCloneContext* context)
{
    bool result = false;
    for (FlowGraphNaturalLoop* loop : m_loops->InReversePostOrder())
    {
        JITDUMP("Considering loop " FMT_LP " to clone for optimizations.\n", loop->GetIndex());
        NaturalLoopIterInfo iterInfo;
        if (loop->AnalyzeIteration(&iterInfo, /* allowMissingBaseCase */ true))
        {
            context->SetLoopIterInfo(loop->GetIndex(), new (this, CMK_LoopClone) NaturalLoopIterInfo(iterInfo));
        }

        if (optIsLoopClonable(loop, context) && optIdentifyLoopOptInfo(loop, context))
        {
            result = true;
        }
        JITDUMP("------------------------------------------------------------\n");
    }
    JITDUMP("\n");
    return result;
}

//----------------------------------------------------------------------------
// optLoopCloningEnabled: Determine whether loop cloning is allowed. It is allowed
// in release builds. For debug builds, use the value of the DOTNET_JitCloneLoops
// flag (which defaults to 1, or allowed).
//
// Return Value:
//      true if loop cloning is allowed, false if disallowed.
//
// static
bool Compiler::optLoopCloningEnabled()
{
#ifdef DEBUG
    return JitConfig.JitCloneLoops() != 0;
#else
    return true;
#endif
}

//------------------------------------------------------------------------
// optCloningHeuristic: Decide whether a loop cloning candidate
//   should actually be cloned, based on a per-call benefit
//   estimate vs a cost estimate.
//
//   The per-call ratio is
//
//       (cycles saved per method call) / (weighted body cost)
//
//   and the loop is cloned only if that ratio is at least the configured
//   threshold JitCloneLoopsMinPerCallRatio (interpreted in hundredths,
//   so the default value 4 means a threshold of 0.04). Higher threshold
//   values are stricter and reject more candidates (fewer clones);
//   setting the threshold to 0 disables the gate and the helper returns
//   true without doing any analysis.
//
// Arguments:
//   loop     - the loop under consideration
//   context  - the loop cloning context (must contain a non-empty
//              LcOptInfo list for this loop)
//
// Return Value:
//   true if the loop should be cloned, false if it should be rejected.
//
bool Compiler::optCloningHeuristic(FlowGraphNaturalLoop* loop, LoopCloneContext* context)
{
    const weight_t minPerCallRatio = (weight_t)JitConfig.JitCloneLoopsMinPerCallRatio() / 100.0;
    if (minPerCallRatio <= 0.0)
    {
        return true;
    }

    JitExpandArrayStack<LcOptInfo*>* optInfos = context->GetLoopOptInfo(loop->GetIndex());
    assert(optInfos != nullptr);
    if (optInfos->Size() == 0)
    {
        return false;
    }

    // Benefit: cycles saved per call, summed across opt-infos and
    // weighted by the per-call execution count of each check block.
    //
    BasicBlock* const header         = loop->GetHeader();
    const weight_t    headerWeight   = header->getBBWeight(this) / BB_UNITY_WEIGHT;
    weight_t          benefitPerCall = 0.0;

    for (unsigned i = 0; i < optInfos->Size(); i++)
    {
        LcOptInfo* const info = optInfos->Get(i);
        weight_t         cyclesSaved;
        BasicBlock*      checkBlock = nullptr;
        switch (info->GetOptType())
        {
            case LcOptInfo::LcJaggedArray:
                cyclesSaved = 2.0;
                checkBlock  = info->AsLcJaggedArrayOptInfo()->arrIndex.useBlock;
                break;
            case LcOptInfo::LcSpan:
                cyclesSaved = 2.0;
                checkBlock  = info->AsLcSpanOptInfo()->spanIndex.useBlock;
                break;
            case LcOptInfo::LcMdArray:
                cyclesSaved = 3.0;
                checkBlock  = info->AsLcMdArrayOptInfo()->useBlock;
                break;
            case LcOptInfo::LcTypeTest:
                cyclesSaved = 3.0;
                checkBlock  = info->AsLcTypeTestOptInfo()->block;
                break;
            case LcOptInfo::LcMethodAddrTest:
                cyclesSaved = 3.0;
                checkBlock  = info->AsLcMethodAddrTestOptInfo()->block;
                break;
            default:
                cyclesSaved = 0.0;
                break;
        }
        const weight_t perCallWeight =
            (checkBlock != nullptr) ? (checkBlock->getBBWeight(this) / BB_UNITY_WEIGHT) : headerWeight;
        benefitPerCall += cyclesSaved * perCallWeight;
    }

    // Cost: tree nodes in the loop body, with each block's contribution scaled
    // by min(1.0, blockWeight / headerWeight) so cold blocks don't over-charge
    // the per-call ratio. The static body size is already capped by
    // JitCloneLoopsSizeLimit in the caller.
    //
    weight_t weightedBodyCost = 0.0;
    loop->VisitLoopBlocks([&, this](BasicBlock* block) {
        unsigned blockNodes   = 0;
        auto     countInBlock = [&blockNodes](GenTree* tree) -> unsigned {
            blockNodes++;
            return 1;
        };
        block->ComplexityExceeds(this, UINT_MAX, countInBlock);

        const weight_t blockWeight = block->getBBWeight(this) / BB_UNITY_WEIGHT;
        const weight_t normWeight  = (headerWeight > 0.0) ? min(1.0, blockWeight / headerWeight) : 1.0;
        weightedBodyCost += normWeight * (weight_t)blockNodes;
        return BasicBlockVisit::Continue;
    });

    if (weightedBodyCost <= 0.0)
    {
        return false;
    }

    const weight_t perCallRatio = benefitPerCall / weightedBodyCost;
    if (perCallRatio < minPerCallRatio)
    {
        JITDUMP(FMT_LP " rejected by cloning heuristic: PerCallRatio=%f < threshold=%f (benefit=%f, weightedCost=%f)\n",
                loop->GetIndex(), perCallRatio, minPerCallRatio, benefitPerCall, weightedBodyCost);
        return false;
    }
    return true;
}

//------------------------------------------------------------------------
// optUnshareMdEffectiveIndices: Make MD array bounds checks that survived cloning
//   hoistable.
//
// Arguments:
//   context - loop cloning context
//
// Notes:
//   MD accesses keep COMMA(STORE tmp = idx - lowerBound, COMMA(BOUNDS_CHECK(tmp, len), tmp))
//   for dimensions whose check no loop could remove (e.g. ones indexed by an outer loop's IV
//   that was not cloned). The in-loop store makes tmp, and so the check and address, look
//   loop-variant. Use the value directly instead so the invariant parts can be hoisted.
//
//   This runs once all loops have been cloned: an outer loop is optimized before the loops it
//   contains, and rewriting a COMMA here would detach the node that a nested loop's LcMdArray
//   candidate refers to.
//
void Compiler::optUnshareMdEffectiveIndices(LoopCloneContext* context)
{
    struct UnshareMdEffIdxVisitor : GenTreeVisitor<UnshareMdEffIdxVisitor>
    {
        enum
        {
            DoPostOrder = true,
        };

        UnshareMdEffIdxVisitor(Compiler* comp)
            : GenTreeVisitor(comp)
        {
        }

        fgWalkResult PostOrderVisit(GenTree** use, GenTree* user)
        {
            GenTree* const node = *use;
            if (!node->OperIs(GT_COMMA) || !node->gtGetOp1()->OperIs(GT_STORE_LCL_VAR) ||
                !node->gtGetOp2()->OperIs(GT_COMMA))
            {
                return WALK_CONTINUE;
            }

            GenTreeLclVar* const store  = node->gtGetOp1()->AsLclVar();
            GenTree* const       inner  = node->gtGetOp2();
            GenTree* const       check  = inner->gtGetOp1();
            GenTree* const       value  = inner->gtGetOp2();
            const unsigned       tmpLcl = store->GetLclNum();
            if (!check->OperIs(GT_BOUNDS_CHECK) || !value->OperIs(GT_LCL_VAR) ||
                (value->AsLclVar()->GetLclNum() != tmpLcl))
            {
                return WALK_CONTINUE;
            }

            GenTree* const checkIndex = check->AsBoundsChk()->GetIndex();
            if (!checkIndex->OperIs(GT_LCL_VAR) || (checkIndex->AsLclVar()->GetLclNum() != tmpLcl))
            {
                return WALK_CONTINUE;
            }

            // Only `idx - MDARR_LOWER_BOUND` with a simple idx: evaluating it twice is cheap and
            // nothing between the two evaluations can change idx.
            GenTree* const data = store->Data();
            if (!data->OperIs(GT_SUB) || !data->gtGetOp2()->OperIs(GT_MDARR_LOWER_BOUND))
            {
                return WALK_CONTINUE;
            }

            GenTree* const idx = data->gtGetOp1();
            if (!idx->IsCnsIntOrI() && (!idx->OperIs(GT_LCL_VAR) || (idx->AsLclVar()->GetLclNum() == tmpLcl) ||
                                        m_compiler->lvaGetDesc(idx->AsLclVar())->IsAddressExposed()))
            {
                return WALK_CONTINUE;
            }

            GenTree* const dataCopy = m_compiler->gtCloneExpr(data);
            if (dataCopy == nullptr)
            {
                return WALK_CONTINUE;
            }

            check->AsBoundsChk()->gtOp1 = data;
            inner->AsOp()->gtOp2        = dataCopy;
            *use                        = inner;
            return WALK_CONTINUE;
        }
    };

    for (Statement* const stmt : context->mdArrayStmts)
    {
        UnshareMdEffIdxVisitor visitor(this);
        visitor.WalkTree(stmt->GetRootNodePointer(), nullptr);
        gtUpdateStmtSideEffects(stmt);
    }
}
//------------------------------------------------------------------------
// optCloneLoops: Implements loop cloning optimization.
//
// Identify loop cloning opportunities, derive loop cloning conditions,
// perform loop cloning, use the derived conditions to choose which
// path to take.
//
// Returns:
//   suitable phase status
//
PhaseStatus Compiler::optCloneLoops()
{
    JITDUMP("\n*************** In optCloneLoops()\n");
    if (m_loops->NumLoops() == 0)
    {
        JITDUMP("  No loops to clone\n");
        return PhaseStatus::MODIFIED_NOTHING;
    }
    if (!optLoopCloningEnabled())
    {
        JITDUMP("  Loop cloning disabled\n");
        return PhaseStatus::MODIFIED_NOTHING;
    }

    LoopCloneContext context((unsigned)m_loops->NumLoops(), getAllocator(CMK_LoopClone));

    // Obtain array optimization candidates in the context.
    if (!optObtainLoopCloningOpts(&context))
    {
        JITDUMP("  No clonable loops\n");
        // TODO: if we can verify that the IR was not modified, we can return PhaseStatus::MODIFIED_NOTHING
        return PhaseStatus::MODIFIED_EVERYTHING;
    }

    unsigned optStaticallyOptimizedLoops = 0;

    // For each loop, derive cloning conditions for the optimization candidates.
    for (FlowGraphNaturalLoop* loop : m_loops->InReversePostOrder())
    {
        JitExpandArrayStack<LcOptInfo*>* optInfos = context.GetLoopOptInfo(loop->GetIndex());
        if (optInfos == nullptr)
        {
            continue;
        }

        if (!optDeriveLoopCloningConditions(loop, &context) || !optComputeDerefConditions(loop, &context))
        {
            JITDUMP("> Conditions could not be obtained\n");
            context.CancelLoopOptInfo(loop->GetIndex());
        }
        else
        {
            bool      allTrue   = false;
            bool      anyFalse  = false;
            const int sizeLimit = JitConfig.JitCloneLoopsSizeLimit();
            auto      countNode = [](GenTree* tree) -> unsigned {
                return 1;
            };

            context.EvaluateConditions(loop->GetIndex(), &allTrue, &anyFalse DEBUGARG(verbose));
            if (anyFalse)
            {
                context.CancelLoopOptInfo(loop->GetIndex());
            }
            else if (allTrue)
            {
                // Perform static optimizations on the fast path since we always
                // have to take the cloned path.
                optPerformStaticOptimizations(loop, &context DEBUGARG(false));

                ++optStaticallyOptimizedLoops;

                // No need to clone.
                context.CancelLoopOptInfo(loop->GetIndex());
            }
            // This is a simple-minded heuristic meant to avoid "runaway" cloning
            // where large loops are cloned.
            // We estimate the size cost of cloning by summing up the number of
            // tree nodes in all statements in all blocks in the loop.
            // This value is compared to a hard-coded threshold, and if bigger,
            // then the method returns false.
            else if ((sizeLimit >= 0) && optLoopComplexityExceeds(loop, (unsigned)sizeLimit, countNode))
            {
                JITDUMP(FMT_LP " exceeds cloning size limit %d\n", loop->GetIndex(), sizeLimit);
                context.CancelLoopOptInfo(loop->GetIndex());
            }
        }
    }

    assert(Metrics.LoopsCloned == 0); // It should be initialized, but not yet changed.
    for (FlowGraphNaturalLoop* loop : m_loops->InReversePostOrder())
    {
        if (context.GetLoopOptInfo(loop->GetIndex()) != nullptr)
        {
            if (!optCloningHeuristic(loop, &context))
            {
                Metrics.LoopsRejectedForInsufficientBenefit++;
                context.CancelLoopOptInfo(loop->GetIndex());
                continue;
            }

            Metrics.LoopsCloned++;
            context.OptimizeConditions(loop->GetIndex() DEBUGARG(verbose));
            context.OptimizeBlockConditions(loop->GetIndex() DEBUGARG(verbose));
            optCloneLoop(loop, &context);
        }
    }

    if (!context.mdArrayStmts.empty())
    {
        optUnshareMdEffectiveIndices(&context);
    }

    if (Metrics.LoopsCloned > 0)
    {
        fgInvalidateDfsTree();
        m_dfsTree = fgComputeDfs();
        m_loops   = FlowGraphNaturalLoops::Find(m_dfsTree);

        if (optCanonicalizeLoops())
        {
            fgInvalidateDfsTree();
            m_dfsTree = fgComputeDfs();
            m_loops   = FlowGraphNaturalLoops::Find(m_dfsTree);
        }

        if (fgIsUsingProfileWeights())
        {
            JITDUMP("optCloneLoops: Profile data needs to be propagated through new loops. Data %s inconsistent.\n",
                    fgPgoConsistent ? "is now" : "was already");
            fgPgoConsistent = false;
        }
    }

#ifdef DEBUG
    if (verbose)
    {
        printf("Loops cloned: %d\n", Metrics.LoopsCloned);
        printf("Loops statically optimized: %d\n", optStaticallyOptimizedLoops);
        printf("After loop cloning:\n");
        fgDispBasicBlocks(/*dumpTrees*/ true);
    }

#endif

    return PhaseStatus::MODIFIED_EVERYTHING;
}
