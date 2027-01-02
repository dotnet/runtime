// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

/*XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX
XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX
XX                                                                           XX
XX                           Importer                                        XX
XX                                                                           XX
XX   Imports the given method and converts it to semantic trees              XX
XX                                                                           XX
XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX
XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX
*/

#include "jitpch.h"
#ifdef _MSC_VER
#pragma hdrstop
#endif

#include "corexcep.h"

/*****************************************************************************
 *
 *  Pushes the given tree on the stack.
 */

void Compiler::impPushOnStack(GenTree* tree, typeInfo ti)
{
    /* Check for overflow. If inlining, we may be using a bigger stack */

    if ((stackState.esStackDepth >= info.compMaxStack) &&
        (stackState.esStackDepth >= impStkSize || !compCurBB->HasFlag(BBF_IMPORTED)))
    {
        BADCODE("stack overflow");
    }

    stackState.esStack[stackState.esStackDepth].seTypeInfo = ti;
    stackState.esStack[stackState.esStackDepth++].val      = tree;

    if (ti.GetSoaRefOperand() != nullptr)
        optMethodFlags |= OMF_HAS_SOA_STACK_REF;

    if (tree->TypeIs(TYP_LONG))
    {
        compLongUsed = true;
    }
    else if (tree->TypeIs(TYP_FLOAT) || tree->TypeIs(TYP_DOUBLE))
    {
        compFloatingPointUsed = true;
    }
}

// helper function that will tell us if the IL instruction at the addr passed
// by param consumes an address at the top of the stack. We use it to save
// us lvAddrTaken
bool Compiler::impILConsumesAddr(const BYTE* codeAddr, const BYTE* codeEndp)
{
    OPCODE opcode = impGetNonPrefixOpcode(codeAddr, codeEndp);
    switch (opcode)
    {
        case CEE_LDFLD:
        {
            return true;
        }

        default:
            break;
    }

    return false;
}

void Compiler::impResolveToken(const BYTE* addr, CORINFO_RESOLVED_TOKEN* pResolvedToken, CorInfoTokenKind kind)
{
    pResolvedToken->tokenContext = impTokenLookupContextHandle;
    pResolvedToken->tokenScope   = info.compScopeHnd;
    pResolvedToken->token        = getU4LittleEndian(addr);
    pResolvedToken->tokenType    = kind;

    info.compCompHnd->resolveToken(pResolvedToken);
}

//------------------------------------------------------------------------
// impPopStack: Pop one tree from the stack.
//
// Returns:
//   The stack entry for the popped tree.
//
StackEntry Compiler::impPopStack()
{
    if (stackState.esStackDepth == 0)
    {
        BADCODE("stack underflow");
    }

    return stackState.esStack[--stackState.esStackDepth];
}

//------------------------------------------------------------------------
// impPopStack: Pop a variable number of trees from the stack.
//
// Arguments:
//   n - The number of trees to pop.
//
void Compiler::impPopStack(unsigned n)
{
    if (stackState.esStackDepth < n)
    {
        BADCODE("stack underflow");
    }

    stackState.esStackDepth -= n;
}

/*****************************************************************************
 *
 *  Peep at n'th (0-based) tree on the top of the stack.
 */

StackEntry& Compiler::impStackTop(unsigned n)
{
    if (stackState.esStackDepth <= n)
    {
        BADCODE("stack underflow");
    }

    return stackState.esStack[stackState.esStackDepth - n - 1];
}

unsigned Compiler::impStackHeight()
{
    return stackState.esStackDepth;
}

/*****************************************************************************
 *  Some of the trees are spilled specially. While unspilling them, or
 *  making a copy, these need to be handled specially. The function
 *  enumerates the operators possible after spilling.
 */

#ifdef DEBUG // only used in asserts
static bool impValidSpilledStackEntry(GenTree* tree)
{
    if (tree->OperIs(GT_LCL_VAR))
    {
        return true;
    }

    if (tree->OperIsConst())
    {
        return true;
    }

    return false;
}
#endif

/*****************************************************************************
 *
 *  The following logic is used to save/restore stack contents.
 *  If 'copy' is true, then we make a copy of the trees on the stack. These
 *  have to all be cloneable/spilled values.
 */

void Compiler::impSaveStackState(SavedStack* savePtr, bool copy)
{
    savePtr->ssDepth = stackState.esStackDepth;

    if (stackState.esStackDepth)
    {
        savePtr->ssTrees = new (this, CMK_ImpStack) StackEntry[stackState.esStackDepth];
        size_t saveSize  = stackState.esStackDepth * sizeof(*savePtr->ssTrees);

        if (copy)
        {
            StackEntry* table = savePtr->ssTrees;

            /* Make a fresh copy of all the stack entries */

            for (unsigned level = 0; level < stackState.esStackDepth; level++, table++)
            {
                table->seTypeInfo = stackState.esStack[level].seTypeInfo;
                GenTree* tree     = stackState.esStack[level].val;

                if (table->seTypeInfo.GetSoaRefOperand() != nullptr)
                {
                    table->val = gtNewMustThrowException(CORINFO_HELP_THROW_PLATFORM_NOT_SUPPORTED, TYP_BYREF, nullptr);
                    continue;
                }

                assert(impValidSpilledStackEntry(tree));

                switch (tree->gtOper)
                {
                    case GT_CNS_INT:
                    case GT_CNS_LNG:
                    case GT_CNS_DBL:
                    case GT_CNS_STR:
#if defined(FEATURE_SIMD)
                    case GT_CNS_VEC:
#endif // FEATURE_SIMD
#if defined(FEATURE_MASKED_HW_INTRINSICS)
                    case GT_CNS_MSK:
#endif // FEATURE_MASKED_HW_INTRINSICS
                    case GT_LCL_VAR:
                        table->val = gtCloneExpr(tree);
                        break;

                    default:
                        assert(!"Bad oper - Not covered by impValidSpilledStackEntry()");
                        break;
                }
            }
        }
        else
        {
            memcpy(savePtr->ssTrees, stackState.esStack, saveSize);
        }
    }
}

void Compiler::impRestoreStackState(SavedStack* savePtr)
{
    stackState.esStackDepth = savePtr->ssDepth;

    if (stackState.esStackDepth)
    {
        memcpy(stackState.esStack, savePtr->ssTrees, stackState.esStackDepth * sizeof(*stackState.esStack));
    }
}

//------------------------------------------------------------------------
// impBeginTreeList: Get the tree list started for a new basic block.
//
void Compiler::impBeginTreeList()
{
    assert(impStmtList == nullptr && impLastStmt == nullptr);
}

/*****************************************************************************
 *
 *  Store the given start and end stmt in the given basic block. This is
 *  mostly called by impEndTreeList(BasicBlock *block). It is called
 *  directly only for handling CEE_LEAVEs out of finally-protected try's.
 */

void Compiler::impEndTreeList(BasicBlock* block, Statement* firstStmt, Statement* lastStmt)
{
    /* Make the list circular, so that we can easily walk it backwards */

    firstStmt->SetPrevStmt(lastStmt);

    /* Store the tree list in the basic block */

    block->SetFirstStmt(firstStmt);

    /* The block should not already be marked as imported */
    assert(!block->HasFlag(BBF_IMPORTED));

    block->SetFlags(BBF_IMPORTED);
}

void Compiler::impEndTreeList(BasicBlock* block)
{
    if (impStmtList == nullptr)
    {
        // The block should not already be marked as imported.
        assert(!block->HasFlag(BBF_IMPORTED));

        // Empty block. Just mark it as imported.
        block->SetFlags(BBF_IMPORTED);
    }
    else
    {
        impEndTreeList(block, impStmtList, impLastStmt);
    }

#ifdef DEBUG
    if (impLastILoffsStmt != nullptr)
    {
        impLastILoffsStmt->SetLastILOffset(compIsForInlining() ? BAD_IL_OFFSET : impCurOpcOffs);
        impLastILoffsStmt = nullptr;
    }
#endif
    impStmtList = impLastStmt = nullptr;
}

/*****************************************************************************
 *
 *  Check that storing the given tree doesnt mess up the semantic order. Note
 *  that this has only limited value as we can only check [0..chkLevel).
 */

void Compiler::impAppendStmtCheck(Statement* stmt, unsigned chkLevel)
{
#ifndef DEBUG
    return;
#else

    if (chkLevel == CHECK_SPILL_ALL)
    {
        chkLevel = stackState.esStackDepth;
    }

    if (stackState.esStackDepth == 0 || chkLevel == 0 || chkLevel == CHECK_SPILL_NONE)
    {
        return;
    }

    GenTree* tree = stmt->GetRootNode();

    // Calls can only be appended if there are no GTF_GLOB_EFFECT on the stack

    if (tree->gtFlags & GTF_CALL)
    {
        for (unsigned level = 0; level < chkLevel; level++)
        {
            assert((stackState.esStack[level].val->gtFlags & GTF_GLOB_EFFECT) == 0);
        }
    }

    if (tree->OperIsStore())
    {
        // For a store to a local variable, all references of that variable have to be spilled.
        // If it is aliased, all calls and indirect accesses have to be spilled.
        if (tree->OperIsLocalStore())
        {
            unsigned lclNum = tree->AsLclVarCommon()->GetLclNum();
            for (unsigned level = 0; level < chkLevel; level++)
            {
                GenTree* stkTree = stackState.esStack[level].val;
                assert(!gtHasRef(stkTree, lclNum) || impIsInvariant(stkTree));
                assert(!lvaTable[lclNum].IsAddressExposed() || ((stkTree->gtFlags & GTF_SIDE_EFFECT) == 0));
            }
        }
        // If the access may be to global memory, all side effects have to be spilled.
        else if ((tree->gtFlags & GTF_GLOB_REF) != 0)
        {
            for (unsigned level = 0; level < chkLevel; level++)
            {
                assert((stackState.esStack[level].val->gtFlags & GTF_GLOB_REF) == 0);
            }
        }
    }
#endif
}

//------------------------------------------------------------------------
// impAppendStmt: Append the given statement to the current block's tree list.
//
//
// Arguments:
//    stmt                   - The statement to add.
//    chkLevel               - [0..chkLevel) is the portion of the stack which we will check
//                             for interference with stmt and spilled if needed.
//    checkConsumedDebugInfo - Whether to check for consumption of impCurStmtDI. impCurStmtDI
//                             marks the debug info of the current boundary and is set when we
//                             start importing IL at that boundary. If this parameter is true,
//                             then the function checks if 'stmt' has been associated with the
//                             current boundary, and if so, clears it so that we do not attach
//                             it to more upcoming statements.
//
void Compiler::impAppendStmt(Statement* stmt, unsigned chkLevel, bool checkConsumedDebugInfo)
{
    if (chkLevel == CHECK_SPILL_ALL)
    {
        chkLevel = stackState.esStackDepth;
    }

    if ((chkLevel != 0) && (chkLevel != CHECK_SPILL_NONE))
    {
        assert(chkLevel <= stackState.esStackDepth);

        // If the statement being appended has any side-effects, check the stack to see if anything
        // needs to be spilled to preserve correct ordering.
        //
        GenTree*     expr  = stmt->GetRootNode();
        GenTreeFlags flags = expr->gtFlags & GTF_ALL_EFFECT;

        // Stores to unaliased locals require special handling. Here, we look for trees that
        // can modify them and spill the references. In doing so, we make two assumptions:
        //
        // 1. All locals which can be modified indirectly are marked as address-exposed or with
        //    "lvHasLdAddrOp" -- we will rely on "impSpillSideEffects(spillGlobEffects: true)"
        //    below to spill them.
        // 2. Trees that assign to unaliased locals are always top-level, possibly under COMMAs (this
        //    avoids having to walk down the tree here), and are a subset of what is recognized here.
        //
        // If any of the above are violated (say for some temps), the relevant code must spill
        // things manually.
        //
        LclVarDsc* dstVarDsc = nullptr;
        if (expr->gtEffectiveVal()->OperIsLocalStore())
        {
            dstVarDsc = lvaGetDesc(expr->gtEffectiveVal()->AsLclVarCommon());
        }
        else if (expr->OperIs(GT_CALL, GT_RET_EXPR)) // The special case of calls with return buffers.
        {
            GenTree* call = expr->OperIs(GT_RET_EXPR) ? expr->AsRetExpr()->gtInlineCandidate : expr;

            if (call->TypeIs(TYP_VOID) && call->AsCall()->ShouldHaveRetBufArg())
            {
                assert(call->AsCall()->gtArgs.HasRetBuffer());
                GenTree* retBuf = call->AsCall()->gtArgs.GetRetBufferArg()->GetNode();

                assert(retBuf->TypeIs(TYP_I_IMPL, TYP_BYREF));

                if (retBuf->OperIs(GT_LCL_ADDR))
                {
                    dstVarDsc = lvaGetDesc(retBuf->AsLclVarCommon());
                }
            }
        }

        // In the case of GT_RET_EXPR any subsequent spills will appear in the wrong place -- after
        // the call. We need to move them to before the call
        //
        Statement* lastStmt = impLastStmt;

        if ((dstVarDsc != nullptr) && !dstVarDsc->IsAddressExposed() && !dstVarDsc->lvHasLdAddrOp)
        {
            impSpillLclRefs(lvaGetLclNum(dstVarDsc), chkLevel);

            if (expr->OperIsLocalStore())
            {
                // For stores, limit the checking to what the value could modify/interfere with.
                GenTree* value = expr->AsLclVarCommon()->Data();
                flags          = value->gtFlags & GTF_ALL_EFFECT;

                // We don't mark indirections off of "aliased" locals with GLOB_REF, but they must still be
                // considered as such in the interference checking.
                if (((flags & GTF_GLOB_REF) == 0) && !impIsAddressInLocal(value) && gtHasLocalsWithAddrOp(value))
                {
                    flags |= GTF_GLOB_REF;
                }
            }
        }

        if (flags != 0)
        {
            // Ordering side effects must not move ahead of global reads.
            impSpillSideEffects((flags & (GTF_ASG | GTF_CALL | GTF_ORDER_SIDEEFF)) != 0,
                                chkLevel DEBUGARG("impAppendStmt"));
        }
        else
        {
            impSpillSpecialSideEff();
        }

        if ((lastStmt != impLastStmt) && expr->OperIs(GT_RET_EXPR))
        {
            GenTree* const call = expr->AsRetExpr()->gtInlineCandidate;
            JITDUMP("\nimpAppendStmt: after sinking a local struct store into inline candidate [%06u], we need to "
                    "reorder subsequent spills.\n",
                    dspTreeID(call));

            // Move all newly appended statements to just before the call's statement.
            // First, find the statement containing the call.
            //
            Statement* insertBeforeStmt = lastStmt;

            while (insertBeforeStmt->GetRootNode() != call)
            {
                assert(insertBeforeStmt != impStmtList);
                insertBeforeStmt = insertBeforeStmt->GetPrevStmt();
            }

            Statement* movingStmt = lastStmt->GetNextStmt();

            JITDUMP("Moving " FMT_STMT " through " FMT_STMT " before " FMT_STMT "\n", movingStmt->GetID(),
                    impLastStmt->GetID(), insertBeforeStmt->GetID());

            // We move these backwards, so must keep moving the insert
            // point to keep them in order.
            //
            while (impLastStmt != lastStmt)
            {
                Statement* movingStmt = impExtractLastStmt();
                impInsertStmtBefore(movingStmt, insertBeforeStmt);
                insertBeforeStmt = movingStmt;
            }
        }
    }

    impAppendStmtCheck(stmt, chkLevel);

    impAppendStmt(stmt);

    // Once we set the current offset as debug info in an appended tree, we are
    // ready to report the following offsets. Note that we need to compare
    // offsets here instead of debug info, since we do not set the "is call"
    // bit in impCurStmtDI.

    if (checkConsumedDebugInfo &&
        (impLastStmt->GetDebugInfo().GetLocation().GetOffset() == impCurStmtDI.GetLocation().GetOffset()))
    {
        impCurStmtOffsSet(BAD_IL_OFFSET);
    }

#ifdef DEBUG
    if (impLastILoffsStmt == nullptr)
    {
        impLastILoffsStmt = stmt;
    }

    if (verbose)
    {
        printf("\n\n");
        gtDispStmt(stmt);
    }
#endif
}

//------------------------------------------------------------------------
// impAppendStmt: Add the statement to the current stmts list.
//
// Arguments:
//    stmt - the statement to add.
//
void Compiler::impAppendStmt(Statement* stmt)
{
    if (impStmtList == nullptr)
    {
        // The stmt is the first in the list.
        impStmtList = stmt;
    }
    else
    {
        // Append the expression statement to the existing list.
        impLastStmt->SetNextStmt(stmt);
        stmt->SetPrevStmt(impLastStmt);
    }
    impLastStmt = stmt;
}

//------------------------------------------------------------------------
// impExtractLastStmt: Extract the last statement from the current stmts list.
//
// Return Value:
//    The extracted statement.
//
// Notes:
//    It assumes that the stmt will be reinserted later.
//
Statement* Compiler::impExtractLastStmt()
{
    assert(impLastStmt != nullptr);

    Statement* stmt = impLastStmt;
    impLastStmt     = impLastStmt->GetPrevStmt();
    if (impLastStmt == nullptr)
    {
        impStmtList = nullptr;
    }
    return stmt;
}

//-------------------------------------------------------------------------
// impInsertStmtBefore: Insert the given "stmt" before "stmtBefore".
//
// Arguments:
//    stmt       - a statement to insert;
//    stmtBefore - an insertion point to insert "stmt" before.
//
void Compiler::impInsertStmtBefore(Statement* stmt, Statement* stmtBefore)
{
    assert(stmt != nullptr);
    assert(stmtBefore != nullptr);

    if (stmtBefore == impStmtList)
    {
        impStmtList = stmt;
    }
    else
    {
        Statement* stmtPrev = stmtBefore->GetPrevStmt();
        stmt->SetPrevStmt(stmtPrev);
        stmtPrev->SetNextStmt(stmt);
    }
    stmt->SetNextStmt(stmtBefore);
    stmtBefore->SetPrevStmt(stmt);
}

//------------------------------------------------------------------------
// impAppendTree: Append the given expression tree to the current block's tree list.
//
//
// Arguments:
//    tree                   - The tree that will be the root of the newly created statement.
//    chkLevel               - [0..chkLevel) is the portion of the stack which we will check
//                             for interference with stmt and spill if needed.
//    di                     - Debug information to associate with the statement.
//    checkConsumedDebugInfo - Whether to check for consumption of impCurStmtDI. impCurStmtDI
//                             marks the debug info of the current boundary and is set when we
//                             start importing IL at that boundary. If this parameter is true,
//                             then the function checks if 'stmt' has been associated with the
//                             current boundary, and if so, clears it so that we do not attach
//                             it to more upcoming statements.
//
// Return value:
//   The newly created statement.
//
Statement* Compiler::impAppendTree(GenTree* tree, unsigned chkLevel, const DebugInfo& di, bool checkConsumedDebugInfo)
{
    assert(tree);

    /* Allocate an 'expression statement' node */

    Statement* stmt = gtNewStmt(tree, di);

    /* Append the statement to the current block's stmt list */

    impAppendStmt(stmt, chkLevel, checkConsumedDebugInfo);

    return stmt;
}

/*****************************************************************************
 *
 *  Append a store of the given value to a temp to the current tree list.
 *  curLevel is the stack level for which the spill to the temp is being done.
 */

void Compiler::impStoreToTemp(unsigned         lclNum,
                              GenTree*         val,
                              unsigned         curLevel,
                              Statement**      pAfterStmt, /* = NULL */
                              const DebugInfo& di,         /* = DebugInfo() */
                              BasicBlock*      block       /* = NULL */
)
{
    GenTree* store = gtNewTempStore(lclNum, val, curLevel, pAfterStmt, di, block);

    if (!store->IsNothingNode())
    {
        if (pAfterStmt)
        {
            Statement* storeStmt = gtNewStmt(store, di);
            fgInsertStmtAfter(block, *pAfterStmt, storeStmt);
            *pAfterStmt = storeStmt;
        }
        else
        {
            impAppendTree(store, curLevel, impCurStmtDI);
        }
    }
}

static bool TypeIs(var_types type1, var_types type2)
{
    return type1 == type2;
}

// Check if type1 matches any type from the list.
template <typename... T>
static bool TypeIs(var_types type1, var_types type2, T... rest)
{
    return TypeIs(type1, type2) || TypeIs(type1, rest...);
}

//------------------------------------------------------------------------
// impCheckImplicitArgumentCoercion: check that the node's type is compatible with
//   the signature's type using ECMA implicit argument coercion table.
//
// Arguments:
//    sigType  - the type in the call signature;
//    nodeType - the node type.
//
// Return Value:
//    true if they are compatible, false otherwise.
//
// Notes:
//   - it is currently allowing byref->long passing, should be fixed in VM;
//   - it can't check long -> native int case on 64-bit platforms,
//      so the behavior is different depending on the target bitness.
//
bool Compiler::impCheckImplicitArgumentCoercion(var_types sigType, var_types nodeType)
{
    if (sigType == nodeType)
    {
        return true;
    }

    if (TypeIs(sigType, TYP_UBYTE, TYP_BYTE, TYP_USHORT, TYP_SHORT, TYP_UINT, TYP_INT))
    {
        if (TypeIs(nodeType, TYP_UBYTE, TYP_BYTE, TYP_USHORT, TYP_SHORT, TYP_UINT, TYP_INT, TYP_I_IMPL))
        {
            return true;
        }
    }
    else if (TypeIs(sigType, TYP_ULONG, TYP_LONG))
    {
        if (TypeIs(nodeType, TYP_LONG))
        {
            return true;
        }
    }
    else if (TypeIs(sigType, TYP_FLOAT, TYP_DOUBLE))
    {
        if (TypeIs(nodeType, TYP_FLOAT, TYP_DOUBLE))
        {
            return true;
        }
    }
    else if (TypeIs(sigType, TYP_BYREF))
    {
        if (TypeIs(nodeType, TYP_I_IMPL))
        {
            return true;
        }

        // This condition tolerates such IL:
        // ;  V00 this              ref  this class-hnd
        // ldarg.0
        // call(byref)
        if (TypeIs(nodeType, TYP_REF))
        {
            return true;
        }
    }
    else if (varTypeIsStruct(sigType))
    {
        if (varTypeIsStruct(nodeType))
        {
            return true;
        }
    }

    // This condition should not be under `else` because `TYP_I_IMPL`
    // intersects with `TYP_LONG` or `TYP_INT`.
    if (TypeIs(sigType, TYP_I_IMPL, TYP_U_IMPL))
    {
        // Note that it allows `ldc.i8 1; call(nint)` on 64-bit platforms,
        // but we can't distinguish `nint` from `long` there.
        if (TypeIs(nodeType, TYP_I_IMPL, TYP_U_IMPL, TYP_INT, TYP_UINT))
        {
            return true;
        }

        // It tolerates IL that ECMA does not allow but that is commonly used.
        // Example:
        //   V02 loc1           struct <RTL_OSVERSIONINFOEX, 32>
        //   ldloca.s     0x2
        //   call(native int)
        if (TypeIs(nodeType, TYP_BYREF))
        {
            return true;
        }
    }

    return false;
}

//------------------------------------------------------------------------
// impStoreStruct: Import a struct store.
//
// Arguments:
//    store        - the store
//    curLevel     - stack level for which a spill may be being done
//    pAfterStmt   - statement to insert any additional statements after
//    di           - debug info for new statements
//    block        - block to insert any additional statements in
//
// Return Value:
//    The tree that should be appended to the statement list that represents the store.
//
// Notes:
//    Temp stores may be appended to impStmtList if spilling is necessary.
//
GenTree* Compiler::impStoreStruct(GenTree*         store,
                                  unsigned         curLevel,
                                  Statement**      pAfterStmt, /* = nullptr */
                                  const DebugInfo& di,         /* = DebugInfo() */
                                  BasicBlock*      block       /* = nullptr */
)
{
    assert(varTypeIsStruct(store) && store->OperIsStore());

    GenTree* src = store->Data();

    assert(store->TypeGet() == src->TypeGet());
    if (store->TypeIs(TYP_STRUCT))
    {
        assert(ClassLayout::AreCompatible(store->GetLayout(this), src->GetLayout(this)));
    }

    DebugInfo usedDI = di;
    if (!usedDI.IsValid())
    {
        usedDI = impCurStmtDI;
    }

    if (src->IsCall())
    {
        GenTreeCall* srcCall = src->AsCall();
        if (srcCall->ShouldHaveRetBufArg())
        {
            // Case of call returning a struct via hidden retbuf arg.

            GenTreeFlags indirFlags = GTF_EMPTY;
            GenTree*     destAddr   = impGetNodeAddr(store, CHECK_SPILL_ALL, GTF_IND_MUST_PRESERVE_FLAGS, &indirFlags);

            // Return buffers cannot have volatile, unaligned, or initclass flags
            if (((indirFlags & GTF_IND_MUST_PRESERVE_FLAGS) != GTF_EMPTY) || !impIsLegalRetBuf(destAddr, srcCall))
            {
                unsigned tmp =
                    lvaGrabTemp(false DEBUGARG(printfAlloc("stack copy for value returned via return buffer")));
                lvaSetStruct(tmp, srcCall->gtRetClsHnd, false);

                GenTree* spilledCall = gtNewStoreLclVarNode(tmp, srcCall);
                spilledCall          = impStoreStruct(spilledCall, curLevel, pAfterStmt, di, block);
                store->Data()        = gtNewOperNode(GT_COMMA, store->TypeGet(), spilledCall,
                                                     gtNewLclvNode(tmp, lvaGetDesc(tmp)->TypeGet()));

                return impStoreStruct(store, curLevel, pAfterStmt, di, block);
            }

            NewCallArg newArg = NewCallArg::Primitive(destAddr).WellKnown(WellKnownArg::RetBuffer);

            if (destAddr->OperIs(GT_LCL_ADDR))
            {
                lvaSetVarDoNotEnregister(destAddr->AsLclVarCommon()->GetLclNum()
                                             DEBUGARG(DoNotEnregisterReason::HiddenBufferStructArg));
            }

#if !defined(TARGET_ARM)
            // Unmanaged instance methods on Windows need the retbuf arg after the first (this) parameter
            if (TargetOS::IsWindows && srcCall->IsUnmanaged())
            {
                if (callConvIsInstanceMethodCallConv(srcCall->GetUnmanagedCallConv()))
                {
#ifdef TARGET_X86
                    // The argument list has already been reversed. Insert the
                    // return buffer as the second-to-last node  so it will be
                    // pushed on to the stack after the user args but before
                    // the native this arg as required by the native ABI.
                    if (srcCall->gtArgs.Args().begin() == srcCall->gtArgs.Args().end())
                    {
                        // Empty arg list
                        srcCall->gtArgs.PushFront(this, newArg);
                    }
                    else if (srcCall->GetUnmanagedCallConv() == CorInfoCallConvExtension::Thiscall)
                    {
                        // For thiscall, the "this" parameter is not included in the argument list reversal,
                        // so we need to put the return buffer as the last parameter.
                        srcCall->gtArgs.PushBack(this, newArg);
                    }
                    else if (srcCall->gtArgs.Args().begin()->GetNext() == nullptr)
                    {
                        // Only 1 arg, so insert at beginning
                        srcCall->gtArgs.PushFront(this, newArg);
                    }
                    else
                    {
                        // Find second last arg
                        CallArg* secondLastArg = nullptr;
                        for (CallArg& arg : srcCall->gtArgs.Args())
                        {
                            assert(arg.GetNext() != nullptr);
                            if (arg.GetNext()->GetNext() == nullptr)
                            {
                                secondLastArg = &arg;
                                break;
                            }
                        }

                        assert(secondLastArg && "Expected to find second last arg");
                        srcCall->gtArgs.InsertAfter(this, secondLastArg, newArg);
                    }

#else
                    if (srcCall->gtArgs.Args().begin() == srcCall->gtArgs.Args().end())
                    {
                        srcCall->gtArgs.PushFront(this, newArg);
                    }
                    else
                    {
                        srcCall->gtArgs.InsertAfter(this, srcCall->gtArgs.Args().begin().GetArg(), newArg);
                    }
#endif
                }
                else
                {
#ifdef TARGET_X86
                    // The argument list has already been reversed.
                    // Insert the return buffer as the last node so it will be pushed on to the stack last
                    // as required by the native ABI.
                    srcCall->gtArgs.PushBack(this, newArg);
#else
                    // insert the return value buffer into the argument list as first byref parameter
                    srcCall->gtArgs.PushFront(this, newArg);
#endif
                }
            }
            else
#endif // !defined(TARGET_ARM)
            {
                // insert the return value buffer into the argument list as first byref parameter after 'this'
                srcCall->gtArgs.InsertAfterThisOrFirst(this, newArg);
            }

            // now returns void, not a struct
            src->gtType = TYP_VOID;

            // return the morphed call node
            return src;
        }

#ifdef UNIX_AMD64_ABI
        if (store->OperIs(GT_STORE_LCL_VAR))
        {
            // TODO-Cleanup: delete this quirk.
            lvaGetDesc(store->AsLclVar())->lvIsMultiRegRet = true;
        }
#endif // UNIX_AMD64_ABI
    }
    else if (src->OperIs(GT_RET_EXPR))
    {
        assert(src->AsRetExpr()->gtInlineCandidate->OperIs(GT_CALL));
        GenTreeCall* call = src->AsRetExpr()->gtInlineCandidate;

        if (call->ShouldHaveRetBufArg())
        {
            // insert the return value buffer into the argument list as first byref parameter after 'this'
            GenTreeFlags indirFlags = GTF_EMPTY;
            GenTree*     destAddr   = impGetNodeAddr(store, CHECK_SPILL_ALL, GTF_IND_MUST_PRESERVE_FLAGS, &indirFlags);

            // Return buffers cannot have volatile, unaligned, or initclass flags
            if (((indirFlags & GTF_IND_MUST_PRESERVE_FLAGS) != GTF_EMPTY) || !impIsLegalRetBuf(destAddr, call))
            {
                unsigned tmp =
                    lvaGrabTemp(false DEBUGARG(printfAlloc("stack copy for value returned via return buffer")));
                lvaSetStruct(tmp, call->gtRetClsHnd, false);
                destAddr = gtNewLclVarAddrNode(tmp, TYP_I_IMPL);

                // Insert address of temp into existing call
                NewCallArg retBufArg = NewCallArg::Primitive(destAddr).WellKnown(WellKnownArg::RetBuffer);
                call->gtArgs.InsertAfterThisOrFirst(this, retBufArg);

                // Now the store needs to copy from the new temp instead.
                call->gtType      = TYP_VOID;
                src->gtType       = TYP_VOID;
                var_types tmpType = lvaGetDesc(tmp)->TypeGet();
                store->Data()     = gtNewOperNode(GT_COMMA, tmpType, src, gtNewLclvNode(tmp, tmpType));
                return impStoreStruct(store, CHECK_SPILL_ALL, pAfterStmt, di, block);
            }

            call->gtArgs.InsertAfterThisOrFirst(this,
                                                NewCallArg::Primitive(destAddr).WellKnown(WellKnownArg::RetBuffer));

            // now returns void, not a struct
            src->gtType  = TYP_VOID;
            call->gtType = TYP_VOID;

            // We already have appended the write to 'dest' GT_CALL's args
            // So now we just return an empty node (pruning the GT_RET_EXPR)
            return src;
        }
    }
    else if (src->OperIs(GT_COMMA))
    {
        GenTree* sideEffectAddressStore = nullptr;
        if (store->OperIs(GT_STORE_BLK, GT_STOREIND) && ((store->AsIndir()->Addr()->gtFlags & GTF_ALL_EFFECT) != 0))
        {
            TempInfo addrTmp         = fgMakeTemp(store->AsIndir()->Addr());
            sideEffectAddressStore   = addrTmp.store;
            store->AsIndir()->Addr() = addrTmp.load;
        }

        if (pAfterStmt)
        {
            // Insert op1 after '*pAfterStmt'
            if (sideEffectAddressStore != nullptr)
            {
                Statement* addrStmt = gtNewStmt(sideEffectAddressStore, usedDI);
                fgInsertStmtAfter(block, *pAfterStmt, addrStmt);
                *pAfterStmt = addrStmt;
            }

            Statement* newStmt = gtNewStmt(src->AsOp()->gtOp1, usedDI);
            fgInsertStmtAfter(block, *pAfterStmt, newStmt);
            *pAfterStmt = newStmt;
        }
        else if (impLastStmt != nullptr)
        {
            // Do the side-effect as a separate statement.
            if (sideEffectAddressStore != nullptr)
            {
                impAppendTree(sideEffectAddressStore, curLevel, usedDI);
            }
            impAppendTree(src->AsOp()->gtOp1, curLevel, usedDI);
        }
        else
        {
            // In this case we have neither been given a statement to insert after, nor are we
            // in the importer where we can append the side effect.
            // Instead, we're going to sink the store below the COMMA.
            store->Data()      = src->AsOp()->gtOp2;
            src->AsOp()->gtOp2 = impStoreStruct(store, curLevel, pAfterStmt, usedDI, block);
            gtUpdateNodeSideEffects(store);
            src->SetAllEffectsFlags(src->AsOp()->gtOp1, src->AsOp()->gtOp2);

            if (sideEffectAddressStore != nullptr)
            {
                src = gtNewOperNode(GT_COMMA, src->TypeGet(), sideEffectAddressStore, src);
            }
            return src;
        }

        // Evaluate the second thing using recursion.
        store->Data() = src->AsOp()->gtOp2;
        gtUpdateNodeSideEffects(store);
        return impStoreStruct(store, curLevel, pAfterStmt, usedDI, block);
    }

    if (store->OperIs(GT_STORE_LCL_VAR) && src->IsMultiRegNode())
    {
        lvaGetDesc(store->AsLclVar())->lvIsMultiRegRet = true;
    }

    return store;
}

//------------------------------------------------------------------------
// impIsLegalRetbuf:
//   Check if a return buffer is of a legal shape.
//
// Arguments:
//   retBuf - The return buffer
//   call   - The call that is passed the return buffer
//
// Return Value:
//   True if it is legal according to ABI and IR invariants.
//
// Notes:
//   ABI requires all return buffers to point to stack. Also, we have an IR
//   invariant for async calls that return buffers must be the address of a
//   local.
//
bool Compiler::impIsLegalRetBuf(GenTree* retBuf, GenTreeCall* call)
{
    if (call->IsAsync())
    {
        // Async calls require LCL_ADDR shape for the retbuf to know where to
        // save the value on resumption.
        if (!retBuf->OperIs(GT_LCL_ADDR))
        {
            return false;
        }

        // LCL_ADDR on an implicit byref will turn into LCL_VAR in morph.
        if (lvaIsImplicitByRefLocal(retBuf->AsLclVarCommon()->GetLclNum()))
        {
            return false;
        }

        return true;
    }

    // The ABI requires the retbuffer to point to stack.
    return !fgAddrCouldBeHeap(retBuf) || eeIsByRefLike(call->gtRetClsHnd);
}

//------------------------------------------------------------------------
// impStoreStructPtr: Store (copy) the structure from 'src' to 'destAddr'.
//
// Arguments:
//    destAddr   - address of the destination of the store
//    value      - value to store
//    curLevel   - stack level for which a spill may be being done
//    indirFlags - flags to be used on the store node
//
// Return Value:
//    The tree that should be appended to the statement list that represents the store.
//
// Notes:
//    Temp stores may be appended to impStmtList if spilling is necessary.
//
GenTree* Compiler::impStoreStructPtr(GenTree* destAddr, GenTree* value, unsigned curLevel, GenTreeFlags indirFlags)
{
    var_types    type   = value->TypeGet();
    ClassLayout* layout = (type == TYP_STRUCT) ? value->GetLayout(this) : nullptr;
    GenTree*     store  = gtNewStoreValueNode(type, layout, destAddr, value, indirFlags);
    store               = impStoreStruct(store, curLevel);

    return store;
}

//------------------------------------------------------------------------
// impGetNodeAddr: Get the address of a value.
//
// Arguments:
//    val                           - The value in question
//    curLevel                      - Stack level for spilling
//    allowedMustPreserveIndirFlags - If 'val' is an indirection and it has any must-preserve indir flags (like
//                                    volatile), then those flags must be included in this mask to be allowed
//                                    through without creating a temp.
//    pIndirFlags                   - [out] Flags that indirs created based on this address can and should set.
//                                    Returned flags are included in the GTF_IND_COPYABLE_FLAGS mask.
//
// Return Value:
//    In case "val" represents a location (is an indirection/local),
//    will return its address. Otherwise, address of a temporary assigned
//    the value of "val" will be returned.
//
GenTree* Compiler::impGetNodeAddr(GenTree*      val,
                                  unsigned      curLevel,
                                  GenTreeFlags  allowedMustPreserveIndirFlags,
                                  GenTreeFlags* pIndirFlags)
{
    *pIndirFlags = GTF_EMPTY;
    switch (val->OperGet())
    {
        case GT_BLK:
        case GT_IND:
        case GT_STOREIND:
        case GT_STORE_BLK:
            if (((val->gtFlags & GTF_IND_MUST_PRESERVE_FLAGS & ~allowedMustPreserveIndirFlags) != 0))
            {
                break;
            }

            *pIndirFlags = val->gtFlags & GTF_IND_COPYABLE_FLAGS;
            return val->AsIndir()->Addr();

        case GT_LCL_VAR:
        case GT_STORE_LCL_VAR:
            val->gtFlags |= GTF_VAR_MOREUSES;
            return gtNewLclVarAddrNode(val->AsLclVar()->GetLclNum(), TYP_BYREF);

        case GT_LCL_FLD:
        case GT_STORE_LCL_FLD:
            val->gtFlags |= GTF_VAR_MOREUSES;
            return gtNewLclAddrNode(val->AsLclFld()->GetLclNum(), val->AsLclFld()->GetLclOffs(), TYP_BYREF);

        case GT_COMMA:
            impAppendTree(val->AsOp()->gtGetOp1(), curLevel, impCurStmtDI);
            return impGetNodeAddr(val->AsOp()->gtGetOp2(), curLevel, allowedMustPreserveIndirFlags, pIndirFlags);

        default:
            break;
    }

    assert(!val->OperIsStore());
    unsigned lclNum = lvaGrabTemp(true DEBUGARG("location for address-of(RValue)"));
    impStoreToTemp(lclNum, val, curLevel);

    // The 'return value' is now address of the temp itself.
    return gtNewLclVarAddrNode(lclNum, TYP_BYREF);
}

//------------------------------------------------------------------------
// impNormStructType: Normalize the type of a (known to be) struct class handle.
//
// Arguments:
//    structHnd        - The class handle for the struct type of interest.
//    pSimdBaseJitType - (optional, default nullptr) - if non-null, and the struct is a SIMD
//                       type, set to the SIMD base JIT type
//
// Return Value:
//    The JIT type for the struct (e.g. TYP_STRUCT, or TYP_SIMD*).
//    It may also modify the compFloatingPointUsed flag if the type is a SIMD type.
//
// Notes:
//    Normalizing the type involves examining the struct type to determine if it should
//    be modified to one that is handled specially by the JIT, possibly being a candidate
//    for full enregistration, e.g. TYP_SIMD16. If the size of the struct is already known
//    call structMightRepresentSIMDType to determine if this api needs to be called.
//
var_types Compiler::impNormStructType(CORINFO_CLASS_HANDLE structHnd, var_types* pSimdBaseJitType)
{
    assert(structHnd != NO_CLASS_HANDLE);

    var_types structType = TYP_STRUCT;

#ifdef FEATURE_SIMD
    if (structMightRepresentSIMDType(structHnd))
    {
        unsigned int sizeBytes;
        var_types    simdBaseType = getBaseTypeAndSizeOfSIMDType(structHnd, &sizeBytes);
        if (simdBaseType != TYP_UNDEF)
        {
            assert((sizeBytes == info.compCompHnd->getClassSize(structHnd)) || (sizeBytes == SIZE_UNKNOWN));
            structType = getSIMDTypeForSize(sizeBytes);
            if (pSimdBaseJitType != nullptr)
            {
                *pSimdBaseJitType = simdBaseType;
            }
            // Also indicate that we use floating point registers.
            compFloatingPointUsed = true;
        }
    }
#endif // FEATURE_SIMD

    return structType;
}

//------------------------------------------------------------------------
// impNormStructVal: Normalize a struct call argument
//
// Spills call-like STRUCT arguments to temporaries. "Unwraps" commas.
//
// Arguments:
//    structVal - The node to normalize
//    curLevel  - The current stack level
//
// Return Value:
//    The normalized "structVal".
//
GenTree* Compiler::impNormStructVal(GenTree* structVal, unsigned curLevel)
{
    assert(varTypeIsStruct(structVal));
    var_types structType = structVal->TypeGet();

    switch (structVal->OperGet())
    {
        case GT_CALL:
        case GT_RET_EXPR:
        {
            unsigned lclNum = lvaGrabTemp(true DEBUGARG("spilled call-like call argument"));
            impStoreToTemp(lclNum, structVal, curLevel);

            // The structVal is now the temp itself
            structVal = gtNewLclvNode(lclNum, structType);
        }
        break;

        case GT_COMMA:
        {
            GenTree* blockNode = structVal->AsOp()->gtOp2;
            assert(blockNode->gtType == structType);

            // Is this GT_COMMA(op1, GT_COMMA())?
            GenTree* parent = structVal;
            if (blockNode->OperIs(GT_COMMA))
            {
                // Find the last node in the comma chain.
                do
                {
                    assert(blockNode->gtType == structType);
                    parent    = blockNode;
                    blockNode = blockNode->AsOp()->gtOp2;
                } while (blockNode->OperIs(GT_COMMA));
            }

            if (blockNode->OperIsBlk())
            {
                // Sink the GT_COMMA below the blockNode addr.
                // That is GT_COMMA(op1, op2=blockNode) is transformed into
                // blockNode(GT_COMMA(TYP_BYREF, op1, op2's op1)).
                //
                // In case of a chained GT_COMMA case, we sink the last
                // GT_COMMA below the blockNode addr.
                GenTree* blockNodeAddr = blockNode->AsOp()->gtOp1;
                assert(blockNodeAddr->TypeIs(TYP_BYREF, TYP_I_IMPL));
                GenTree* commaNode       = parent;
                commaNode->gtType        = blockNodeAddr->gtType;
                commaNode->AsOp()->gtOp2 = blockNodeAddr;
                blockNode->AsOp()->gtOp1 = commaNode;
                blockNode->AddAllEffectsFlags(commaNode);
                if (parent == structVal)
                {
                    structVal = blockNode;
                }
            }
        }
        break;

        default:
            break;
    }

    return structVal;
}

/******************************************************************************/
// Given a type token, generate code that will evaluate to the correct
// handle representation of that token (type handle, field handle, or method handle)
//
// For most cases, the handle is determined at compile-time, and the code
// generated is simply an embedded handle.
//
// Run-time lookup is required if the enclosing method is shared between instantiations
// and the token refers to formal type parameters whose instantiation is not known
// at compile-time.
//
GenTree* Compiler::impTokenToHandle(CORINFO_RESOLVED_TOKEN* pResolvedToken,
                                    bool*                   pRuntimeLookup /* = NULL */,
                                    bool                    importParent /* = false */)
{
    assert(!fgGlobalMorph);

    CORINFO_GENERICHANDLE_RESULT embedInfo;
    info.compCompHnd->embedGenericHandle(pResolvedToken, importParent, info.compMethodHnd, &embedInfo);

    if (pRuntimeLookup)
    {
        *pRuntimeLookup = embedInfo.lookup.lookupKind.needsRuntimeLookup;
    }

    // Generate the full lookup tree. May be null if we're abandoning an inline attempt.
    GenTreeFlags handleType = importParent ? GTF_ICON_CLASS_HDL : gtTokenToIconFlags(pResolvedToken->token);
    GenTree*     result     = impLookupToTree(&embedInfo.lookup, handleType, embedInfo.compileTimeHandle);

    // If we have a result and it requires runtime lookup, wrap it in a runtime lookup node.
    if ((result != nullptr) && embedInfo.lookup.lookupKind.needsRuntimeLookup)
    {
        result = gtNewRuntimeLookup(embedInfo.compileTimeHandle, embedInfo.handleType, result);
    }

    return result;
}

GenTree* Compiler::impLookupToTree(CORINFO_LOOKUP* pLookup, GenTreeFlags handleFlags, void* compileTimeHandle)
{
    if (!pLookup->lookupKind.needsRuntimeLookup)
    {
        // No runtime lookup is required.
        // Access is direct or memory-indirect (of a fixed address) reference

        CORINFO_GENERIC_HANDLE handle       = nullptr;
        void*                  pIndirection = nullptr;
        assert(pLookup->constLookup.accessType != IAT_PPVALUE && pLookup->constLookup.accessType != IAT_RELPVALUE);

        if (pLookup->constLookup.accessType == IAT_VALUE)
        {
            handle = pLookup->constLookup.handle;
        }
        else if (pLookup->constLookup.accessType == IAT_PVALUE)
        {
            pIndirection = pLookup->constLookup.addr;
        }
        GenTree* addr = gtNewIconEmbHndNode(handle, pIndirection, handleFlags, compileTimeHandle);

#ifdef DEBUG
        size_t handleToTrack;
        if (handleFlags == GTF_ICON_TOKEN_HDL)
        {
            handleToTrack = 0;
        }
        else
        {
            handleToTrack = (size_t)compileTimeHandle;
        }

        if (handle != nullptr)
        {
            addr->AsIntCon()->SetTargetHandle(handleToTrack);
        }
        else
        {
            addr->gtGetOp1()->AsIntCon()->SetTargetHandle(handleToTrack);
        }
#endif
        return addr;
    }

    if (pLookup->lookupKind.runtimeLookupKind == CORINFO_LOOKUP_NOT_SUPPORTED)
    {
        // Runtime does not support inlining of all shapes of runtime lookups
        // Inlining has to be aborted in such a case
        assert(compIsForInlining());
        compInlineResult->NoteFatal(InlineObservation::CALLSITE_GENERIC_DICTIONARY_LOOKUP);
        return nullptr;
    }

    // Need to use dictionary-based access which depends on the typeContext
    // which is only available at runtime, not at compile-time.
    return impRuntimeLookupToTree(pLookup, compileTimeHandle);
}

#ifdef FEATURE_READYTORUN
//------------------------------------------------------------------------
// impIsCastHelperEligibleForClassProbe: Checks whether a tree is a cast helper eligible to
//    to be profiled and then optimized with PGO data
//
// Arguments:
//    tree - the tree object to check
//
// Returns:
//    true if the tree is a cast helper eligible to be profiled
//
bool Compiler::impIsCastHelperEligibleForClassProbe(GenTree* tree)
{
    if (!opts.IsInstrumented() || (IsAot() && !fgR2RCastProfiling) || (JitConfig.JitProfileCasts() != 1))
    {
        return false;
    }

    if (tree->IsHelperCall())
    {
        switch (tree->AsCall()->GetHelperNum())
        {
            case CORINFO_HELP_ISINSTANCEOFINTERFACE:
            case CORINFO_HELP_ISINSTANCEOFARRAY:
            case CORINFO_HELP_ISINSTANCEOFCLASS:
            case CORINFO_HELP_ISINSTANCEOFANY:
            case CORINFO_HELP_CHKCASTINTERFACE:
            case CORINFO_HELP_CHKCASTARRAY:
            case CORINFO_HELP_CHKCASTCLASS:
            case CORINFO_HELP_CHKCASTANY:
                return true;
            default:
                break;
        }
    }
    return false;
}

//------------------------------------------------------------------------
// impIsCastHelperMayHaveProfileData: Checks whether a tree is a cast helper that might
//    have profile data
//
// Arguments:
//    tree - the tree object to check
//
// Returns:
//    true if the tree is a cast helper with potential profile data
//
bool Compiler::impIsCastHelperMayHaveProfileData(CorInfoHelpFunc helper)
{
    if ((JitConfig.JitConsumeProfileForCasts() != 1) || !opts.jitFlags->IsSet(JitFlags::JIT_FLAG_PGO_OPT))
    {
        return false;
    }

    switch (helper)
    {
        case CORINFO_HELP_ISINSTANCEOFINTERFACE:
        case CORINFO_HELP_ISINSTANCEOFARRAY:
        case CORINFO_HELP_ISINSTANCEOFCLASS:
        case CORINFO_HELP_ISINSTANCEOFANY:
        case CORINFO_HELP_CHKCASTINTERFACE:
        case CORINFO_HELP_CHKCASTARRAY:
        case CORINFO_HELP_CHKCASTCLASS:
        case CORINFO_HELP_CHKCASTANY:
            return true;
        default:
            return false;
    }
}

GenTreeCall* Compiler::impReadyToRunHelperToTree(CORINFO_RESOLVED_TOKEN* pResolvedToken,
                                                 CorInfoHelpFunc         helper,
                                                 var_types               type,
                                                 GenTree*                arg1)
{
    CORINFO_CONST_LOOKUP lookup;
    if (!info.compCompHnd->getReadyToRunHelper(pResolvedToken, helper, info.compMethodHnd, &lookup))
    {
        return nullptr;
    }

    GenTreeCall* op1 = gtNewHelperCallNode(helper, type, arg1);

    op1->setEntryPoint(lookup);

    if (IsStaticHelperEligibleForExpansion(op1))
    {
        // Keep class handle attached to the helper call since it's difficult to restore it
        // Keep class handle attached to the helper call since it's difficult to restore it.
        op1->gtInitClsHnd = pResolvedToken->hClass;
    }

    return op1;
}
#endif

GenTree* Compiler::impMethodPointer(CORINFO_CALL_INFO* pCallInfo)
{
    GenTree* op1 = nullptr;

    switch (pCallInfo->kind)
    {
        case CORINFO_CALL:
            op1 = new (this, GT_FTN_ADDR) GenTreeFptrVal(TYP_I_IMPL, pCallInfo->hMethod);

#ifdef FEATURE_READYTORUN
            if (IsAot())
            {
                op1->AsFptrVal()->gtEntryPoint = pCallInfo->codePointerLookup.constLookup;
            }
#endif
            break;

        case CORINFO_CALL_CODE_POINTER:
            op1 = impLookupToTree(&pCallInfo->codePointerLookup, GTF_ICON_FTN_ADDR, pCallInfo->hMethod);
            break;

        default:
            noway_assert(!"unknown call kind");
            break;
    }

    return op1;
}

//------------------------------------------------------------------------
// getRuntimeContextTree: find pointer to context for runtime lookup.
//
// Arguments:
//    kind - lookup kind.
//
// Return Value:
//    Return GenTree pointer to generic shared context.
//
// Notes:
//    Reports about generic context using.

GenTree* Compiler::getRuntimeContextTree(CORINFO_RUNTIME_LOOKUP_KIND kind)
{
    GenTree* ctxTree;

    // Collectible types requires that for shared generic code, if we use the generic context parameter
    // that we report it. Conservatively mark the root method as using generic context, MARK_LOCAL_VARS phase
    // will clean it up if it turns out to be unnecessary.
    impInlineRoot()->lvaGenericsContextInUse = true;

    // Always use generic context from the callsite if we're inlining and it's available.
    if (compIsForInlining() && (impInlineInfo->inlInstParamArgInfo != nullptr))
    {
        // Create a dummy lclInfo node, we know that nobody's going to do stloc or take address
        // of the generic context, so we don't need to scan IL for it.
        InlLclVarInfo lclInfo = {};
        lclInfo.lclTypeInfo   = TYP_I_IMPL;
        ctxTree               = impInlineFetchArg(*impInlineInfo->inlInstParamArgInfo, lclInfo);
        assert(ctxTree != nullptr);
        assert(ctxTree->TypeIs(TYP_I_IMPL));
        // We don't need to worry about GTF_VAR_CONTEXT here, it should be set on the callsite anyway.
    }
    else if (kind == CORINFO_LOOKUP_THISOBJ)
    {
        // Use "this" from the callsite if we're inlining
        if (compIsForInlining())
        {
            // "this" is always the first argument in inlArgInfo
            assert(impInlineInfo->argCnt > 0);
            assert(impInlineInfo->inlArgInfo[0].argIsThis);

            ctxTree = impInlineFetchArg(impInlineInfo->inlArgInfo[0], impInlineInfo->lclVarInfo[0]);

            // "this" is expected to be always a local, and we must mark it as a context
            assert(ctxTree->OperIs(GT_LCL_VAR));
            ctxTree->gtFlags |= GTF_VAR_CONTEXT;
        }
        else
        {
            assert(info.compThisArg != BAD_VAR_NUM);
            ctxTree = gtNewLclvNode(info.compThisArg, TYP_REF);
            ctxTree->gtFlags |= GTF_VAR_CONTEXT;
        }

        // context is the method table pointer of the this object
        ctxTree = gtNewMethodTableLookup(ctxTree);
    }
    else
    {
        assert((kind == CORINFO_LOOKUP_METHODPARAM) || (kind == CORINFO_LOOKUP_CLASSPARAM));

        // Exact method descriptor as passed in
        ctxTree = gtNewLclvNode(impInlineRoot()->info.compTypeCtxtArg, TYP_I_IMPL);
        ctxTree->gtFlags |= GTF_VAR_CONTEXT;
    }
    return ctxTree;
}

/*****************************************************************************/
/* Import a dictionary lookup to access a handle in code shared between
   generic instantiations.
   The lookup depends on the typeContext which is only available at
   runtime, and not at compile-time.
   pLookup->token1 and pLookup->token2 specify the handle that is needed.
   The cases are:

   1. pLookup->indirections == CORINFO_USEHELPER : Call a helper passing it the
      instantiation-specific handle, and the tokens to lookup the handle.
   2. pLookup->indirections == CORINFO_USENULL : Pass null. Callee won't dereference
      the context.
   3. pLookup->indirections != CORINFO_USEHELPER or CORINFO_USENULL :
      2a. pLookup->testForNull == false : Dereference the instantiation-specific handle
          to get the handle.
      2b. pLookup->testForNull == true : Dereference the instantiation-specific handle.
          If it is non-NULL, it is the handle required. Else, call a helper
          to lookup the handle.
 */

GenTree* Compiler::impRuntimeLookupToTree(CORINFO_LOOKUP* pLookup, void* compileTimeHandle)
{
    GenTree* ctxTree = getRuntimeContextTree(pLookup->lookupKind.runtimeLookupKind);

    CORINFO_RUNTIME_LOOKUP* pRuntimeLookup = &pLookup->runtimeLookup;
    // It's available only via the run-time helper function
    if (pRuntimeLookup->indirections == CORINFO_USEHELPER)
    {
        return gtNewRuntimeLookupHelperCallNode(pRuntimeLookup, ctxTree, compileTimeHandle);
    }

#ifdef FEATURE_READYTORUN
    if (pRuntimeLookup->indirections == CORINFO_USENULL)
    {
        return gtNewIconNode(0, TYP_I_IMPL);
    }
#endif

    if (pRuntimeLookup->testForNull)
    {
        // Import just a helper call and mark it for late expansion in fgExpandRuntimeLookups phase
        assert(pRuntimeLookup->indirections != 0);
        GenTreeCall* helperCall = gtNewRuntimeLookupHelperCallNode(pRuntimeLookup, ctxTree, compileTimeHandle);

        // Spilling it to a temp improves CQ (mainly in Tier0)
        unsigned callLclNum = lvaGrabTemp(true DEBUGARG("spilling helperCall"));
        impStoreToTemp(callLclNum, helperCall, CHECK_SPILL_NONE);
        return gtNewLclvNode(callLclNum, helperCall->TypeGet());
    }

    // Size-check is not expected without testForNull
    assert(pRuntimeLookup->sizeOffset == CORINFO_NO_SIZE_CHECK);

    // Slot pointer
    GenTree* slotPtrTree = ctxTree;
    GenTree* indOffTree  = nullptr;

    // TODO-CQ: consider relaxing where it's safe to do so
    const bool ctxTreeIsInvariant = !compIsForInlining();

    // Applied repeated indirections
    for (WORD i = 0; i < pRuntimeLookup->indirections; i++)
    {
        if ((i == 1 && pRuntimeLookup->indirectFirstOffset) || (i == 2 && pRuntimeLookup->indirectSecondOffset))
        {
            indOffTree = impCloneExpr(slotPtrTree, &slotPtrTree, CHECK_SPILL_ALL,
                                      nullptr DEBUGARG("impRuntimeLookup indirectOffset"));
        }

        if (i != 0)
        {
            slotPtrTree = gtNewIndir(TYP_I_IMPL, slotPtrTree,
                                     ctxTreeIsInvariant ? (GTF_IND_NONFAULTING | GTF_IND_INVARIANT) : GTF_EMPTY);
        }

        if ((i == 1 && pRuntimeLookup->indirectFirstOffset) || (i == 2 && pRuntimeLookup->indirectSecondOffset))
        {
            slotPtrTree = gtNewOperNode(GT_ADD, TYP_I_IMPL, indOffTree, slotPtrTree);
        }

        if (pRuntimeLookup->offsets[i] != 0)
        {
            slotPtrTree =
                gtNewOperNode(GT_ADD, TYP_I_IMPL, slotPtrTree, gtNewIconNode(pRuntimeLookup->offsets[i], TYP_I_IMPL));
        }
    }

    // No null test required
    assert(!pRuntimeLookup->testForNull);

    if (pRuntimeLookup->indirections == 0)
    {
        return slotPtrTree;
    }

    slotPtrTree =
        gtNewIndir(TYP_I_IMPL, slotPtrTree, ctxTreeIsInvariant ? (GTF_IND_NONFAULTING | GTF_IND_INVARIANT) : GTF_EMPTY);

    return slotPtrTree;
}

struct RecursiveGuard
{
public:
    RecursiveGuard()
    {
        m_pAddress = nullptr;
    }

    ~RecursiveGuard()
    {
        if (m_pAddress)
        {
            *m_pAddress = false;
        }
    }

    void Init(bool* pAddress, bool bInitialize)
    {
        assert(pAddress && *pAddress == false && "Recursive guard violation");
        m_pAddress = pAddress;

        if (bInitialize)
        {
            *m_pAddress = true;
        }
    }

protected:
    bool* m_pAddress;
};

bool Compiler::impSpillStackEntry(unsigned level,
                                  unsigned tnum
#ifdef DEBUG
                                  ,
                                  bool        bAssertOnRecursion,
                                  const char* reason
#endif
)
{
    typeInfo& entryType = stackState.esStack[level].seTypeInfo;
    if (entryType.GetSoaRefOperand() != nullptr)
    {
        // The reference components are already in stable temporaries. Materialize the
        // rejection tree only when a consumer requires an ordinary stack slot.
        if (tnum == BAD_VAR_NUM)
            return true;
        entryType = typeInfo(TYP_BYREF);
    }

#ifdef DEBUG
    RecursiveGuard guard;
    guard.Init(&impNestedStackSpill, bAssertOnRecursion);
#endif

    GenTree* tree = stackState.esStack[level].val;

    /* Allocate a temp if we haven't been asked to use a particular one */

    if (tnum != BAD_VAR_NUM && (tnum >= lvaCount))
    {
        return false;
    }

    bool isNewTemp = false;

    if (tnum == BAD_VAR_NUM)
    {
        tnum      = lvaGrabTemp(true DEBUGARG(reason));
        isNewTemp = true;
    }

    /* Assign the spilled entry to the temp */
    impStoreToTemp(tnum, tree, level);

    if (isNewTemp)
    {
        assert(lvaTable[tnum].lvSingleDef == 0);
        lvaTable[tnum].lvSingleDef = 1;
        JITDUMP("Marked V%02u as a single def temp\n", tnum);

        // If temp is newly introduced and a ref type, grab what type info we can.
        if (lvaTable[tnum].lvType == TYP_REF)
        {
            CORINFO_CLASS_HANDLE stkHnd = stackState.esStack[level].seTypeInfo.GetClassHandleForObjRef();
            lvaSetClass(tnum, tree, stkHnd);
        }

        // If we're assigning a GT_RET_EXPR, note the temp over on the call,
        // so the inliner can use it in case it needs a return spill temp.
        if (tree->OperIs(GT_RET_EXPR))
        {
            JITDUMP("\n*** see V%02u = GT_RET_EXPR, noting temp\n", tnum);
            GenTreeCall* call = tree->AsRetExpr()->gtInlineCandidate->AsCall();
            if (call->IsGuardedDevirtualizationCandidate())
            {
                for (uint8_t i = 0; i < call->GetInlineCandidatesCount(); i++)
                {
                    call->GetGDVCandidateInfo(i)->preexistingSpillTemp = tnum;
                }
            }
            else
            {
                call->AsCall()->GetSingleInlineCandidateInfo()->preexistingSpillTemp = tnum;
            }
        }
    }

    // The tree type may be modified by impStoreToTemp, so use the type of the lclVar.
    var_types type                = genActualType(lvaTable[tnum].TypeGet());
    GenTree*  temp                = gtNewLclvNode(tnum, type);
    stackState.esStack[level].val = temp;

    return true;
}

/*****************************************************************************
 *
 *  Ensure that the stack has only spilled values
 */

void Compiler::impSpillStackEnsure(bool spillLeaves)
{
    assert(!spillLeaves || opts.compDbgCode);

    for (unsigned level = 0; level < stackState.esStackDepth; level++)
    {
        GenTree* tree = stackState.esStack[level].val;

        if (!spillLeaves && tree->OperIsLeaf())
        {
            continue;
        }

        // Temps introduced by the importer itself don't need to be spilled

        bool isTempLcl = tree->OperIs(GT_LCL_VAR) && (tree->AsLclVarCommon()->GetLclNum() >= info.compLocalsCount);

        if (isTempLcl)
        {
            continue;
        }

        impSpillStackEntry(level, BAD_VAR_NUM DEBUGARG(false) DEBUGARG("impSpillStackEnsure"));
    }
}

/*****************************************************************************
 *
 *  If the stack contains any trees with side effects in them, assign those
 *  trees to temps and append the stores to the statement list.
 *  On return the stack is guaranteed to be empty.
 */

void Compiler::impEvalSideEffects()
{
    impSpillSideEffects(false, CHECK_SPILL_ALL DEBUGARG("impEvalSideEffects"));
    stackState.esStackDepth = 0;
}

/*****************************************************************************
 *
 *  If the stack entry is a tree with side effects in it, assign that
 *  tree to a temp and replace it on the stack with refs to its temp.
 *  i is the stack entry which will be checked and spilled.
 */

void Compiler::impSpillSideEffect(bool spillGlobEffects, unsigned i DEBUGARG(const char* reason))
{
    assert(i <= stackState.esStackDepth);

    GenTreeFlags spillFlags = spillGlobEffects ? GTF_ALL_EFFECT : (GTF_SIDE_EFFECT | GTF_ORDER_SIDEEFF);
    GenTree*     tree       = stackState.esStack[i].val;

    if ((tree->gtFlags & spillFlags) != 0 ||
        (spillGlobEffects &&           // Only consider the following when  spillGlobEffects == true
         !impIsAddressInLocal(tree) && // No need to spill the LCL_ADDR nodes.
         gtHasLocalsWithAddrOp(tree))) // Spill if we still see GT_LCL_VAR that contains lvHasLdAddrOp or
                                       // lvAddrTaken flag.
    {
        impSpillStackEntry(i, BAD_VAR_NUM DEBUGARG(false) DEBUGARG(reason));
    }
}

/*****************************************************************************
 *
 *  If the stack contains any trees with side effects in them, assign those
 *  trees to temps and replace them on the stack with refs to their temps.
 *  [0..chkLevel) is the portion of the stack which will be checked and spilled.
 */

void Compiler::impSpillSideEffects(bool spillGlobEffects, unsigned chkLevel DEBUGARG(const char* reason))
{
    assert(chkLevel != CHECK_SPILL_NONE);

    /* Before we make any appends to the tree list we must spill the
     * "special" side effects (GTF_ORDER_SIDEEFF on a GT_CATCH_ARG) */

    impSpillSpecialSideEff();

    if (chkLevel == CHECK_SPILL_ALL)
    {
        chkLevel = stackState.esStackDepth;
    }

    assert(chkLevel <= stackState.esStackDepth);

    for (unsigned i = 0; i < chkLevel; i++)
    {
        impSpillSideEffect(spillGlobEffects, i DEBUGARG(reason));
    }
}

/*****************************************************************************
 *
 *  If the stack contains any trees with special side effects in them, assign
 *  those trees to temps and replace them on the stack with refs to their temps.
 */

void Compiler::impSpillSpecialSideEff()
{
    // Only exception objects need to be carefully handled

    if (compCurBB->CatchTypeIs(BBCT_NONE))
    {
        return;
    }

    for (unsigned level = 0; level < stackState.esStackDepth; level++)
    {
        GenTree* tree = stackState.esStack[level].val;
        // Make sure if we have an exception object in the sub tree we spill ourselves.
        if (gtHasCatchArg(tree))
        {
            impSpillStackEntry(level, BAD_VAR_NUM DEBUGARG(false) DEBUGARG("impSpillSpecialSideEff"));
        }
    }
}

//------------------------------------------------------------------------
// impSpillLclRefs: Spill all trees referencing the given local.
//
// Arguments:
//    lclNum   - The local's number
//    chkLevel - Height (exclusive) of the portion of the stack to check
//
void Compiler::impSpillLclRefs(unsigned lclNum, unsigned chkLevel)
{
    // Before we make any appends to the tree list we must spill the
    // "special" side effects (GTF_ORDER_SIDEEFF) - GT_CATCH_ARG.
    impSpillSpecialSideEff();

    if (chkLevel == CHECK_SPILL_ALL)
    {
        chkLevel = stackState.esStackDepth;
    }

    assert(chkLevel <= stackState.esStackDepth);

    for (unsigned level = 0; level < chkLevel; level++)
    {
        GenTree* tree = stackState.esStack[level].val;

        /* If the tree may throw an exception, and the block has a handler,
           then we need to spill stores to the local if the local is on entry
           to the handler. Just spill 'em all without considering the liveness */

        bool xcptnCaught = ehBlockHasExnFlowDsc(compCurBB) && (tree->gtFlags & (GTF_CALL | GTF_EXCEPT));

        /* Skip the tree if it doesn't have an affected reference,
           unless xcptnCaught */

        if (xcptnCaught || gtHasRef(tree, lclNum))
        {
            impSpillStackEntry(level, BAD_VAR_NUM DEBUGARG(false) DEBUGARG("impSpillLclRefs"));
        }
    }
}

//------------------------------------------------------------------------
// impPushCatchArgOnStack: Push catch arg onto the stack.
//
// Arguments:
//   hndBlk - first block of the catch handler
//   clsHnd - type being caught
//   isSingleBlockFilter - true if catch has single block filtger
//
// Returns:
//   the basic block of the actual handler.
//
// Notes:
//  If there are jumps to the beginning of the handler, insert basic block
//  and spill catch arg to a temp. Update the handler block if necessary.
//
BasicBlock* Compiler::impPushCatchArgOnStack(BasicBlock* hndBlk, CORINFO_CLASS_HANDLE clsHnd, bool isSingleBlockFilter)
{
    // Do not inject the basic block twice on reimport. This should be
    // hit only under JIT stress. See if the block is the one we injected.
    // Note that EH canonicalization can inject internal blocks here. We might
    // be able to re-use such a block (but we don't, right now).
    if (hndBlk->HasAllFlags(BBF_IMPORTED | BBF_INTERNAL | BBF_DONT_REMOVE))
    {
        Statement* stmt = hndBlk->firstStmt();

        if (stmt != nullptr)
        {
            GenTree* tree = stmt->GetRootNode();
            assert(tree != nullptr);

            if (tree->OperIs(GT_STORE_LCL_VAR) && tree->AsLclVar()->Data()->OperIs(GT_CATCH_ARG))
            {
                tree = gtNewLclvNode(tree->AsLclVar()->GetLclNum(), TYP_REF);

                impPushOnStack(tree, typeInfo(clsHnd));

                return hndBlk->Next();
            }
        }

        // If we get here, it must have been some other kind of internal block. It's possible that
        // someone prepended something to our injected block, but that's unlikely.
    }

    /* Push the exception address value on the stack */
    GenTree* arg = new (this, GT_CATCH_ARG) GenTree(GT_CATCH_ARG, TYP_REF);

    /* Mark the node as having a side-effect - i.e. cannot be
     * moved around since it is tied to a fixed location (EAX) */
    arg->SetHasOrderingSideEffect();

#if defined(JIT32_GCENCODER)
    const bool forceInsertNewBlock = isSingleBlockFilter || compStressCompile(STRESS_CATCH_ARG, 5);
#else
    const bool forceInsertNewBlock = compStressCompile(STRESS_CATCH_ARG, 5);
#endif // defined(JIT32_GCENCODER)

    // Spill GT_CATCH_ARG to a temp if there are jumps to the beginning of the handler.
    //
    // For typical normal handlers we expect ref count to be 2 here (one artificial, one for
    // the edge from the xxx...)
    //
    if ((hndBlk->bbRefs > 2) || forceInsertNewBlock)
    {
        // Create extra basic block for the spill
        //
        BasicBlock* newBlk = fgNewBBbefore(BBJ_ALWAYS, hndBlk, /* extendRegion */ true);
        newBlk->SetFlags(BBF_IMPORTED | BBF_DONT_REMOVE);
        newBlk->inheritWeight(hndBlk);
        newBlk->bbCodeOffs = hndBlk->bbCodeOffs;

        FlowEdge* const newEdge = fgAddRefPred(hndBlk, newBlk);
        newBlk->SetTargetEdge(newEdge);

        // Spill into a temp.
        unsigned tempNum         = lvaGrabTemp(false DEBUGARG("SpillCatchArg"));
        lvaTable[tempNum].lvType = TYP_REF;
        GenTree* argStore        = gtNewTempStore(tempNum, arg);
        arg                      = gtNewLclvNode(tempNum, TYP_REF);

        hndBlk->bbStkTempsIn = tempNum;

        Statement* argStmt;

        if (info.compStmtOffsetsImplicit & ICorDebugInfo::CALL_SITE_BOUNDARIES)
        {
            // Report the debug info. impImportBlockCode won't treat the actual handler as exception block and thus
            // won't do it for us.
            // TODO-Bug: Should be reported with ICorDebugInfo::CALL_SITE?
            impCurStmtDI =
                DebugInfo(compInlineContext, ILLocation(newBlk->bbCodeOffs, ICorDebugInfo::SOURCE_TYPE_INVALID));
            argStmt = gtNewStmt(argStore, impCurStmtDI);
        }
        else
        {
            argStmt = gtNewStmt(argStore);
        }

        fgInsertStmtAtEnd(newBlk, argStmt);
    }

    impPushOnStack(arg, typeInfo(clsHnd));

    return hndBlk;
}

/*****************************************************************************
 *
 *  Given a tree, clone it. *pClone is set to the cloned tree.
 *  Returns the original tree if the cloning was easy,
 *   else returns the temp to which the tree had to be spilled to.
 *  If the tree has side-effects, it will be spilled to a temp.
 */

GenTree* Compiler::impCloneExpr(GenTree*               tree,
                                GenTree**              pClone,
                                unsigned               curLevel,
                                Statement** pAfterStmt DEBUGARG(const char* reason))
{
    if (!(tree->gtFlags & GTF_GLOB_EFFECT))
    {
        GenTree* clone = gtClone(tree, true);

        if (clone)
        {
            *pClone = clone;
            return tree;
        }
    }

    /* Store the operand in a temp and return the temp */

    unsigned temp = lvaGrabTemp(true DEBUGARG(reason));

    // impStoreToTemp() may change tree->gtType to TYP_VOID for calls which
    // return a struct type. It also may modify the struct type to a more
    // specialized type (e.g. a SIMD type).  So we will get the type from
    // the lclVar AFTER calling impStoreToTemp().

    impStoreToTemp(temp, tree, curLevel, pAfterStmt, impCurStmtDI);
    var_types type = genActualType(lvaTable[temp].TypeGet());

    *pClone = gtNewLclvNode(temp, type);
    return gtNewLclvNode(temp, type);
}

//------------------------------------------------------------------------
// impCreateDIWithCurrentStackInfo: Create a DebugInfo instance with the
// specified IL offset and 'is call' bit, using the current stack to determine
// whether to set the 'stack empty' bit.
//
// Arguments:
//    offs   - the IL offset for the DebugInfo
//    isCall - whether the created DebugInfo should have the IsCall bit set
//
// Return Value:
//    The DebugInfo instance.
//
DebugInfo Compiler::impCreateDIWithCurrentStackInfo(IL_OFFSET offs, bool isCall)
{
    assert(offs != BAD_IL_OFFSET);

    unsigned sourceTypes = 0;

    if (isCall)
    {
        sourceTypes |= ICorDebugInfo::CALL_INSTRUCTION;
    }
    if (stackState.esStackDepth <= 0)
    {
        sourceTypes |= ICorDebugInfo::STACK_EMPTY;
    }

    return DebugInfo(compInlineContext, ILLocation(offs, (ICorDebugInfo::SourceTypes)sourceTypes));
}

//------------------------------------------------------------------------
// impCurStmtOffsSet: Set the "current debug info" to attach to statements that
// we are generating next.
//
// Arguments:
//    offs - the IL offset
//
// Remarks:
//    This function will be called in the main IL processing loop when it is
//    determined that we have reached a location in the IL stream for which we
//    want to report debug information. This is the main way we determine which
//    statements to report debug info for to the EE: for other statements, they
//    will have no debug information attached.
//
void Compiler::impCurStmtOffsSet(IL_OFFSET offs)
{
    if (offs == BAD_IL_OFFSET)
    {
        impCurStmtDI = DebugInfo(compInlineContext, ILLocation());
    }
    else
    {
        impCurStmtDI = impCreateDIWithCurrentStackInfo(offs, false);
    }
}

//------------------------------------------------------------------------
// impCanSpillNow: check is it possible to spill all values from eeStack to local variables.
//
// Arguments:
//    prevOpcode - last importer opcode
//
// Return Value:
//    true if it is legal, false if it could be a sequence that we do not want to divide.
bool Compiler::impCanSpillNow(OPCODE prevOpcode)
{
    // Don't spill after ldtoken, newarr and newobj, because it could be a part of the InitializeArray sequence.
    // Avoid breaking up to guarantee that impInitializeArrayIntrinsic can succeed.
    return (prevOpcode != CEE_LDTOKEN) && (prevOpcode != CEE_NEWARR) && (prevOpcode != CEE_NEWOBJ);
}

/*****************************************************************************
 *
 *  Remember the instr offset for the statements
 *
 *  When we do impAppendTree(tree), we can't set stmt->SetLastILOffset(impCurOpcOffs),
 *  if the append was done because of a partial stack spill,
 *  as some of the trees corresponding to code up to impCurOpcOffs might
 *  still be sitting on the stack.
 *  So we delay calling of SetLastILOffset() until impNoteLastILoffs().
 *  This should be called when an opcode finally/explicitly causes
 *  impAppendTree(tree) to be called (as opposed to being called because of
 *  a spill caused by the opcode)
 */

#ifdef DEBUG

void Compiler::impNoteLastILoffs()
{
    if (impLastILoffsStmt == nullptr)
    {
        // We should have added a statement for the current basic block
        // Is this assert correct ?

        assert(impLastStmt);

        impLastStmt->SetLastILOffset(compIsForInlining() ? BAD_IL_OFFSET : impCurOpcOffs);
    }
    else
    {
        impLastILoffsStmt->SetLastILOffset(compIsForInlining() ? BAD_IL_OFFSET : impCurOpcOffs);
        impLastILoffsStmt = nullptr;
    }
}

#endif // DEBUG

/*****************************************************************************
 * We don't create any GenTree (excluding spills) for a branch.
 * For debugging info, we need a placeholder so that we can note
 * the IL offset in gtStmt.gtStmtOffs. So append an empty statement.
 */

void Compiler::impNoteBranchOffs()
{
    if (opts.compDbgCode)
    {
        impAppendTree(gtNewNothingNode(), CHECK_SPILL_NONE, impCurStmtDI);
    }
}

/*****************************************************************************
 * Locate the next stmt boundary for which we need to record info.
 * We will have to spill the stack at such boundaries if it is not
 * already empty.
 * Returns the next stmt boundary (after the start of the block)
 */

unsigned Compiler::impInitBlockLineInfo()
{
    /* Assume the block does not correspond with any IL offset. This prevents
       us from reporting extra offsets. Extra mappings can cause confusing
       stepping, especially if the extra mapping is a jump-target, and the
       debugger does not ignore extra mappings, but instead rewinds to the
       nearest known offset */

    impCurStmtOffsSet(BAD_IL_OFFSET);

    IL_OFFSET blockOffs = compCurBB->bbCodeOffs;

    if ((stackState.esStackDepth == 0) && (info.compStmtOffsetsImplicit & ICorDebugInfo::STACK_EMPTY_BOUNDARIES))
    {
        impCurStmtOffsSet(blockOffs);
    }

    /* Always report IL offset 0 or some tests get confused.
       Probably a good idea anyways */

    if (blockOffs == 0)
    {
        impCurStmtOffsSet(blockOffs);
    }

    if (!info.compStmtOffsetsCount)
    {
        return ~0;
    }

    /* Find the lowest explicit stmt boundary within the block */

    /* Start looking at an entry that is based on our instr offset */

    unsigned index = (info.compStmtOffsetsCount * blockOffs) / info.compILCodeSize;

    if (index >= info.compStmtOffsetsCount)
    {
        index = info.compStmtOffsetsCount - 1;
    }

    /* If we've guessed too far, back up */

    while (index > 0 && info.compStmtOffsets[index - 1] >= blockOffs)
    {
        index--;
    }

    /* If we guessed short, advance ahead */

    while (info.compStmtOffsets[index] < blockOffs)
    {
        index++;

        if (index == info.compStmtOffsetsCount)
        {
            return info.compStmtOffsetsCount;
        }
    }

    assert(index < info.compStmtOffsetsCount);

    if (info.compStmtOffsets[index] == blockOffs)
    {
        /* There is an explicit boundary for the start of this basic block.
           So we will start with bbCodeOffs. Else we will wait until we
           get to the next explicit boundary */

        impCurStmtOffsSet(blockOffs);

        index++;
    }

    return index;
}

/*****************************************************************************/

bool Compiler::impOpcodeIsCallOpcode(OPCODE opcode)
{
    switch (opcode)
    {
        case CEE_CALL:
        case CEE_CALLI:
        case CEE_CALLVIRT:
            return true;

        default:
            return false;
    }
}

/*****************************************************************************/

static bool impOpcodeIsCallSiteBoundary(OPCODE opcode)
{
    switch (opcode)
    {
        case CEE_CALL:
        case CEE_CALLI:
        case CEE_CALLVIRT:
        case CEE_JMP:
        case CEE_NEWOBJ:
        case CEE_NEWARR:
            return true;

        default:
            return false;
    }
}

/*****************************************************************************/

// One might think it is worth caching these values, but results indicate
// that it isn't.
// In addition, caching them causes SuperPMI to be unable to completely
// encapsulate an individual method context.
CORINFO_CLASS_HANDLE Compiler::impGetRefAnyClass()
{
    CORINFO_CLASS_HANDLE refAnyClass = info.compCompHnd->getBuiltinClass(CLASSID_TYPED_BYREF);
    assert(refAnyClass != (CORINFO_CLASS_HANDLE) nullptr);
    return refAnyClass;
}

CORINFO_CLASS_HANDLE Compiler::impGetTypeHandleClass()
{
    CORINFO_CLASS_HANDLE typeHandleClass = info.compCompHnd->getBuiltinClass(CLASSID_TYPE_HANDLE);
    assert(typeHandleClass != (CORINFO_CLASS_HANDLE) nullptr);
    return typeHandleClass;
}

CORINFO_CLASS_HANDLE Compiler::impGetRuntimeArgumentHandle()
{
    CORINFO_CLASS_HANDLE argIteratorClass = info.compCompHnd->getBuiltinClass(CLASSID_ARGUMENT_HANDLE);
    assert(argIteratorClass != (CORINFO_CLASS_HANDLE) nullptr);
    return argIteratorClass;
}

CORINFO_CLASS_HANDLE Compiler::impGetStringClass()
{
    CORINFO_CLASS_HANDLE stringClass = info.compCompHnd->getBuiltinClass(CLASSID_STRING);
    assert(stringClass != (CORINFO_CLASS_HANDLE) nullptr);
    return stringClass;
}

CORINFO_CLASS_HANDLE Compiler::impGetObjectClass()
{
    CORINFO_CLASS_HANDLE objectClass = info.compCompHnd->getBuiltinClass(CLASSID_SYSTEM_OBJECT);
    assert(objectClass != (CORINFO_CLASS_HANDLE) nullptr);
    return objectClass;
}

/*****************************************************************************
 *  "&var" can be used either as TYP_BYREF or TYP_I_IMPL, but we
 *  set its type to TYP_BYREF when we create it. We know if it can be
 *  changed to TYP_I_IMPL only at the point where we use it
 */

/* static */
void Compiler::impBashVarAddrsToI(GenTree* tree1, GenTree* tree2)
{
    if (tree1->OperIs(GT_LCL_ADDR))
    {
        tree1->gtType = TYP_I_IMPL;
    }

    if (tree2 && tree2->OperIs(GT_LCL_ADDR))
    {
        tree2->gtType = TYP_I_IMPL;
    }
}

/*****************************************************************************
 *  TYP_INT and TYP_I_IMPL can be used almost interchangeably, but we want
 *  to make that an explicit cast in our trees, so any implicit casts that
 *  exist in the IL (at least on 64-bit where TYP_I_IMPL != TYP_INT) are
 *  turned into explicit casts here.
 *  We also allow an implicit conversion of a ldnull into a TYP_I_IMPL(0)
 */
GenTree* Compiler::impImplicitIorI4Cast(GenTree* tree, var_types dstTyp, bool zeroExtend)
{
    var_types currType   = genActualType(tree);
    var_types wantedType = genActualType(dstTyp);

    if (wantedType != currType)
    {
        // Automatic upcast for a GT_CNS_INT into TYP_I_IMPL
        if (tree->IsCnsIntOrI() && varTypeIsI(dstTyp))
        {
            if ((currType == TYP_REF) && (tree->AsIntCon()->IconValue() == 0))
            {
                tree->gtType = TYP_I_IMPL;
            }
#ifdef TARGET_64BIT
            else if (currType == TYP_INT)
            {
                tree->gtType = TYP_I_IMPL;
            }
#endif // TARGET_64BIT
        }
#ifdef TARGET_64BIT
        else if (varTypeIsI(wantedType) && (currType == TYP_INT))
        {
            // Note that this allows TYP_INT to be cast to a TYP_I_IMPL when wantedType is a TYP_BYREF or TYP_REF
            tree = gtNewCastNode(TYP_I_IMPL, tree, zeroExtend, TYP_I_IMPL);
        }
        else if ((wantedType == TYP_INT) && varTypeIsI(currType))
        {
            // Note that this allows TYP_BYREF or TYP_REF to be cast to a TYP_INT
            tree = gtNewCastNode(TYP_INT, tree, false, TYP_INT);
        }
#endif // TARGET_64BIT
    }

    return tree;
}

/*****************************************************************************
 *  TYP_FLOAT and TYP_DOUBLE can be used almost interchangeably in most cases,
 *  but we want to make that an explicit cast in our trees, so any implicit casts
 *  that exist in the IL are turned into explicit casts here.
 */

GenTree* Compiler::impImplicitR4orR8Cast(GenTree* tree, var_types dstTyp)
{
    if (varTypeIsFloating(tree) && varTypeIsFloating(dstTyp) && (dstTyp != tree->gtType))
    {
        tree = gtNewCastNode(dstTyp, tree, false, dstTyp);
    }

    return tree;
}

GenTree* Compiler::impTypeIsAssignable(GenTree* typeTo, GenTree* typeFrom)
{
    // Optimize patterns like:
    //
    //   typeof(TTo).IsAssignableFrom(typeof(TTFrom))
    //   valueTypeVar.GetType().IsAssignableFrom(typeof(TTFrom))
    //   typeof(TTFrom).IsAssignableTo(typeof(TTo))
    //   typeof(TTFrom).IsAssignableTo(valueTypeVar.GetType())
    //
    // to true/false

    // make sure both arguments are `typeof()`
    CORINFO_CLASS_HANDLE hClassTo   = NO_CLASS_HANDLE;
    CORINFO_CLASS_HANDLE hClassFrom = NO_CLASS_HANDLE;
    if (gtIsTypeof(typeTo, &hClassTo) && gtIsTypeof(typeFrom, &hClassFrom))
    {
        TypeCompareState castResult = info.compCompHnd->compareTypesForCast(hClassFrom, hClassTo);
        if (castResult == TypeCompareState::May)
        {
            // requires runtime check
            // e.g. __Canon, COMObjects, Nullable
            return nullptr;
        }

        GenTreeIntCon* retNode = gtNewIconNode((castResult == TypeCompareState::Must) ? 1 : 0);
        impPopStack(); // drop both CORINFO_HELP_TYPEHANDLE_TO_RUNTIMETYPE calls
        impPopStack();

        return retNode;
    }

    return nullptr;
}

//------------------------------------------------------------------------
// impGetGenericTypeDefinition: gets the generic type definition from a 'typeof' expression.
//
// Arguments:
//    type - The 'GenTree' node to inspect.
//
// Notes:
//    If successful, this method will call 'impPopStack()' before returning.
//
GenTree* Compiler::impGetGenericTypeDefinition(GenTree* type)
{
    // This intrinsic requires the first arg to be some `typeof()` expression,
    // ie. it applies to cases such as `typeof(...).GetGenericTypeDefinition()`.
    CORINFO_CLASS_HANDLE hClassType = NO_CLASS_HANDLE;
    if (gtIsTypeof(type, &hClassType))
    {
        // Check that the 'typeof()' expression is being used on a type that is in fact generic.
        // If that is not the case, we don't expand the intrinsic. This will end up using
        // the usual Type.GetGenericTypeDefinition() at runtime, which will throw in this case.
        if (info.compCompHnd->getTypeInstantiationArgument(hClassType, 0) != NO_CLASS_HANDLE)
        {
            CORINFO_CLASS_HANDLE hClassResult = info.compCompHnd->getTypeDefinition(hClassType);

            GenTree* handle  = gtNewIconEmbClsHndNode(hClassResult);
            GenTree* retNode = gtNewHelperCallNode(CORINFO_HELP_TYPEHANDLE_TO_RUNTIMETYPE, TYP_REF, handle);

            // Drop the typeof(T) node
            impPopStack();

            return retNode;
        }
    }

    return nullptr;
}

typeInfo Compiler::makeTypeInfoForLocal(unsigned lclNum)
{
    LclVarDsc* varDsc = lvaGetDesc(lclNum);

    if (varDsc->TypeIs(TYP_REF))
    {
        return typeInfo(varDsc->lvClassHnd);
    }

    return typeInfo(varDsc->TypeGet());
}

typeInfo Compiler::makeTypeInfo(CorInfoType ciType, CORINFO_CLASS_HANDLE clsHnd)
{
    if (ciType == CORINFO_TYPE_CLASS)
    {
        return typeInfo(clsHnd);
    }

    return typeInfo(JITtype2varType(ciType));
}

typeInfo Compiler::makeTypeInfo(CORINFO_CLASS_HANDLE clsHnd)
{
    assert(clsHnd != NO_CLASS_HANDLE);
    return makeTypeInfo(info.compCompHnd->asCorInfoType(clsHnd), clsHnd);
}

/*****************************************************************************
 *
 *  Check if a TailCall is legal.
 */

bool Compiler::checkTailCallConstraint(OPCODE                  opcode,
                                       CORINFO_RESOLVED_TOKEN* pResolvedToken,
                                       CORINFO_RESOLVED_TOKEN* pConstrainedResolvedToken)
{
    DWORD            mflags;
    CORINFO_SIG_INFO sig;

    CORINFO_METHOD_HANDLE methodHnd       = nullptr;
    CORINFO_CLASS_HANDLE  methodClassHnd  = nullptr;
    unsigned              methodClassFlgs = 0;

    assert(impOpcodeIsCallOpcode(opcode));

    if (compIsForInlining())
    {
        return false;
    }

    // For calli, check that this is not a virtual method.
    if (opcode == CEE_CALLI)
    {
        /* Get the call sig */
        eeGetSig(pResolvedToken->token, pResolvedToken->tokenScope, pResolvedToken->tokenContext, &sig);

        // We don't know the target method, so we have to infer the flags, or
        // assume the worst-case.
        mflags = (sig.callConv & CORINFO_CALLCONV_HASTHIS) ? 0 : CORINFO_FLG_STATIC;
    }
    else
    {
        methodHnd = pResolvedToken->hMethod;

        mflags = info.compCompHnd->getMethodAttribs(methodHnd);

        // In generic code we pair the method handle with its owning class to get the exact method signature.
        methodClassHnd = pResolvedToken->hClass;
        assert(methodClassHnd != NO_CLASS_HANDLE);

        eeGetMethodSig(methodHnd, &sig, methodClassHnd);

        // opcode specific check
        methodClassFlgs = info.compCompHnd->getClassAttribs(methodClassHnd);
    }

    // We must have got the methodClassHnd if opcode is not CEE_CALLI
    assert((methodHnd != nullptr && methodClassHnd != NO_CLASS_HANDLE) || opcode == CEE_CALLI);

    if ((sig.callConv & CORINFO_CALLCONV_MASK) == CORINFO_CALLCONV_VARARG)
    {
        eeGetCallSiteSig(pResolvedToken->token, pResolvedToken->tokenScope, pResolvedToken->tokenContext, &sig);
    }

    // Check compatibility of the arguments.
    unsigned int            argCount = sig.numArgs;
    CORINFO_ARG_LIST_HANDLE args;
    args = sig.args;
    while (argCount--)
    {
        // For unsafe code, we might have parameters containing pointer to the stack location.
        // Disallow the tailcall for this kind.
        CORINFO_CLASS_HANDLE classHandle;
        CorInfoType          ciType = strip(info.compCompHnd->getArgType(&sig, args, &classHandle));
        if ((ciType == CORINFO_TYPE_PTR) || (ciType == CORINFO_TYPE_BYREF))
        {
            return false;
        }

        // Check that the argument is not a byref-like for tailcalls.
        if ((ciType == CORINFO_TYPE_VALUECLASS) && eeIsByRefLike(classHandle))
        {
            return false;
        }

        args = info.compCompHnd->getArgNext(args);
    }

    unsigned popCount = sig.totalILArgs();

    // Check for 'this' which is on non-static methods, not called via NEWOBJ
    if ((mflags & CORINFO_FLG_STATIC) == 0)
    {
        if (opcode == CEE_CALLI)
        {
            // For CALLI, we don't know the methodClassHnd. Therefore, let's check the "this" object on the stack.
            if (!impStackTop(popCount).val->TypeIs(TYP_REF))
            {
                return false;
            }
        }
        else
        {
            // Check that the "this" argument is not a byref.
            if (TypeHandleToVarType(methodClassHnd) != TYP_REF)
            {
                return false;
            }
        }
    }

    // Tail calls on constrained calls should be illegal too:
    // when instantiated at a value type, a constrained call may pass the address of a stack allocated value
    if (pConstrainedResolvedToken != nullptr)
    {
        return false;
    }

    // Get the exact view of the signature for an array method
    if (sig.retType != CORINFO_TYPE_VOID)
    {
        if ((methodClassFlgs & CORINFO_FLG_ARRAY) != 0)
        {
            assert(opcode != CEE_CALLI);
            eeGetCallSiteSig(pResolvedToken->token, pResolvedToken->tokenScope, pResolvedToken->tokenContext, &sig);
        }
    }

    var_types calleeRetType = genActualType(JITtype2varType(sig.retType));
    var_types callerRetType = genActualType(JITtype2varType(info.compMethodInfo->args.retType));

    // Normalize TYP_FLOAT to TYP_DOUBLE (it is ok to return one as the other and vice versa).
    calleeRetType = (calleeRetType == TYP_FLOAT) ? TYP_DOUBLE : calleeRetType;
    callerRetType = (callerRetType == TYP_FLOAT) ? TYP_DOUBLE : callerRetType;

    // Make sure the types match.
    if (calleeRetType != callerRetType)
    {
        return false;
    }
    else if ((callerRetType == TYP_STRUCT) && (sig.retTypeClass != info.compMethodInfo->args.retTypeClass))
    {
        return false;
    }

    // For tailcall, stack must be empty.
    if (stackState.esStackDepth != popCount)
    {
        return false;
    }

    return true; // Yes, tailcall is legal
}

GenTree* Compiler::impImportLdvirtftn(GenTree*                thisPtr,
                                      CORINFO_RESOLVED_TOKEN* pResolvedToken,
                                      CORINFO_CALL_INFO*      pCallInfo)
{
    const bool isInterface = (pCallInfo->classFlags & CORINFO_FLG_INTERFACE) == CORINFO_FLG_INTERFACE;

    if ((pCallInfo->methodFlags & CORINFO_FLG_EnC) && !isInterface)
    {
        NO_WAY("Virtual call to a function added via EnC is not supported");
    }

    GenTreeCall* call = nullptr;

    // NativeAOT generic virtual method
    if ((pCallInfo->sig.sigInst.methInstCount != 0) && IsTargetAbi(CORINFO_NATIVEAOT_ABI))
    {
        GenTree* dispatchCell = impLookupToTree(&pCallInfo->codePointerLookup, GTF_ICON_FTN_ADDR, pCallInfo->hMethod);
        if (dispatchCell == nullptr)
        {
            assert(compDonotInline());
            return nullptr;
        }

        call = gtNewVirtualFunctionLookupHelperCallNode(CORINFO_HELP_GVMLOOKUP_FOR_SLOT, TYP_I_IMPL, thisPtr,
                                                        dispatchCell);
    }
#if defined(TARGET_WASMARCH) || defined(TARGET_X86)
    else if (IsNativeAot() && isInterface)
    {
        GenTree* dispatchCell = impLookupToTree(&pCallInfo->codePointerLookup, GTF_ICON_GLOBAL_PTR, nullptr);
        if (dispatchCell == nullptr)
        {
            assert(compDonotInline());
            return nullptr;
        }

        call = gtNewVirtualFunctionLookupHelperCallNode(CORINFO_HELP_INTERFACELOOKUP_FOR_SLOT, TYP_I_IMPL, thisPtr,
                                                        dispatchCell);
        call->gtFlags |= GTF_CALL_NULLCHECK;
    }
#endif

    // Wasm R2R cannot use the CORINFO_HELP_READYTORUN_VIRTUAL_FUNC_PTR fast path because it
    // relies on DelayLoad_Helper_Obj dynamic-helper thunks, which are not implemented on wasm.
    // Fall through to the runtime CORINFO_HELP_VIRTUAL_FUNC_PTR helper instead.
#ifdef FEATURE_READYTORUN
#ifdef TARGET_WASMARCH
    else if (IsNativeAot())
#else
    else if (IsAot())
#endif
    {
        if (!pCallInfo->exactContextNeedsRuntimeLookup)
        {
#ifdef TARGET_WASMARCH
            call = gtNewHelperCallNode(CORINFO_HELP_READYTORUN_VIRTUAL_FUNC_PTR, TYP_I_IMPL);
            call->gtArgs.PushFront(this, NewCallArg::Primitive(thisPtr).WellKnown(WellKnownArg::ThisPointer));
            call->gtFlags |= GTF_CALL_NULLCHECK | (thisPtr->gtFlags & GTF_ALL_EFFECT);
#else
            call = gtNewHelperCallNode(CORINFO_HELP_READYTORUN_VIRTUAL_FUNC_PTR, TYP_I_IMPL, thisPtr);
#endif
            call->setEntryPoint(pCallInfo->codePointerLookup.constLookup);
        }
        // We need a runtime lookup. NativeAOT has a ReadyToRun helper for that too.
        else if (IsTargetAbi(CORINFO_NATIVEAOT_ABI))
        {
            GenTree* ctxTree = getRuntimeContextTree(pCallInfo->codePointerLookup.lookupKind.runtimeLookupKind);

            assert(pCallInfo->codePointerLookup.runtimeLookup.indirections == CORINFO_USEHELPER);
            call = gtNewRuntimeLookupHelperCallNode(&pCallInfo->codePointerLookup.runtimeLookup, ctxTree, nullptr);
        }
    }
#endif // FEATURE_READYTORUN

    if (call == nullptr)
    {
        // Get the exact descriptor for the static callsite
        GenTree* exactTypeDesc = impParentClassTokenToHandle(pResolvedToken);
        if (exactTypeDesc == nullptr)
        {
            assert(compIsForInlining());
            return nullptr;
        }

        GenTree* exactMethodDesc = impTokenToHandle(pResolvedToken);
        if (exactMethodDesc == nullptr)
        {
            assert(compIsForInlining());
            return nullptr;
        }

        // Call helper function.  This gets the target address of the final destination callsite.
        //
        call = gtNewVirtualFunctionLookupHelperCallNode(CORINFO_HELP_VIRTUAL_FUNC_PTR, TYP_I_IMPL, thisPtr,
                                                        exactMethodDesc, exactTypeDesc);
    }

    assert(call != nullptr);

    if (isInterface)
    {
        // Annotate helper so later on if helper result is unconsumed we know it is not sound
        // to optimize the call into a null check.
        //
        call->gtCallMoreFlags |= GTF_CALL_M_LDVIRTFTN_INTERFACE;
    }

    return call;
}

#if defined(FEATURE_HW_INTRINSICS)
//----------------------------------------------------------------------------------------------
// Compiler::impSimdCreateScalarHalf: Creates a new Vector128.CreateScalar node for a System.Half value
//
//  Arguments:
//    op1 - The System.Half value
//
// Returns:
//    The Vector128.CreateScalar node that contains op1
//
// Notes:
//    This may append a temp store, which spills the import stack. Callers with multiple
//    operands must therefore materialize the last operand first and leave the preceding
//    ones on the import stack until then, so that IL evaluation order is preserved.
//
GenTree* Compiler::impSimdCreateScalarHalf(GenTree* op1)
{
    unsigned op1Tmp;

    if (!op1->OperIs(GT_LCL_VAR))
    {
        op1Tmp = lvaGrabTemp(true DEBUGARG("System.Half tmp"));
        impStoreToTemp(op1Tmp, op1, CHECK_SPILL_ALL);
    }
    else
    {
        op1Tmp = op1->AsLclVarCommon()->GetLclNum();
    }

    op1 = gtNewLclFldNode(op1Tmp, TYP_USHORT, 0);
    return gtNewSimdCreateScalarNode(TYP_SIMD16, op1, TYP_USHORT, 16);
}

//----------------------------------------------------------------------------------------------
// Compiler::impSimdToScalarHalf: Creates a new Vector128.ToScalar node for a System.Half value
//
//  Arguments:
//    op1        - The Vector128 from which to extract the System.Half value
//    halfClsHnd - The class handle for System.Half
//
// Returns:
//    The System.Half value extracted from op1
//
GenTree* Compiler::impSimdToScalarHalf(GenTree* op1, CORINFO_CLASS_HANDLE halfClsHnd)
{
    assert(isSystemHalfClass(halfClsHnd));

    unsigned resTmp = lvaGrabTemp(true DEBUGARG("System.Half tmp"));
    lvaSetStruct(resTmp, halfClsHnd, false);

    op1 = gtNewSimdToScalarNode(TYP_INT, op1, TYP_USHORT, 16);
    op1 = gtNewStoreLclFldNode(resTmp, TYP_USHORT, 0, op1);

    impAppendTree(op1, CHECK_SPILL_ALL, impCurStmtDI);
    return gtNewLclvNode(resTmp, TYP_STRUCT);
}
#endif // FEATURE_HW_INTRINSICS

//------------------------------------------------------------------------
// impInlineUnboxNullable: Generate code for unboxing Nullable<T> from an object (obj)
//     We either inline the unbox operation (if profitable) or call the helper.
//     The inline expansion is as follows:
//
//     Nullable<T> result;
//     if (obj == null)
//     {
//         result = default;
//     }
//     else if (obj->pMT == <real-boxed-type>)
//     {
//         result._hasValue = true;
//         result._value = *(T*)(obj + sizeof(void*));
//     }
//     else
//     {
//         result = CORINFO_HELP_UNBOX_NULLABLE(&result, nullableCls, obj);
//     }
//
// Arguments:
//     nullableCls     - class handle representing the Nullable<T> type
//     nullableClsNode - tree node representing the Nullable<T> type (can be a runtime lookup tree)
//     obj             - object to unbox
//
// Return Value:
//     A local node representing the unboxed value (Nullable<T>)
//
GenTree* Compiler::impInlineUnboxNullable(CORINFO_CLASS_HANDLE nullableCls, GenTree* nullableClsNode, GenTree* obj)
{
    assert(info.compCompHnd->isNullableType(nullableCls) == TypeCompareState::Must);

    unsigned resultTmp = lvaGrabTemp(true DEBUGARG("Nullable<T> tmp"));
    lvaSetStruct(resultTmp, nullableCls, false);
    lvaGetDesc(resultTmp)->lvHasLdAddrOp = true;
    GenTreeLclFld* resultAddr            = gtNewLclAddrNode(resultTmp, 0);

    // Check profitability of inlining the unbox operation
    bool shouldExpandInline = !compCurBB->isRunRarely() && opts.OptimizationEnabled() && !eeIsSharedInst(nullableCls);

    // It's less profitable to inline the unbox operation if the underlying type is too large
    CORINFO_CLASS_HANDLE unboxType = NO_CLASS_HANDLE;
    if (shouldExpandInline)
    {
        // The underlying type of the nullable:
        unboxType          = info.compCompHnd->getTypeForBox(nullableCls);
        shouldExpandInline = info.compCompHnd->getClassSize(unboxType) <= getUnrollThreshold(Memcpy);
    }

    if (!shouldExpandInline)
    {
        // No expansion needed, just call the helper
        GenTreeCall* call =
            gtNewHelperCallNode(CORINFO_HELP_UNBOX_NULLABLE, TYP_VOID, resultAddr, nullableClsNode, obj);
        impAppendTree(call, CHECK_SPILL_ALL, impCurStmtDI);
        return gtNewLclvNode(resultTmp, TYP_STRUCT);
    }

    // Clone the object (and spill side effects)
    GenTree* objClone;
    obj = impCloneExpr(obj, &objClone, CHECK_SPILL_ALL, nullptr DEBUGARG("op1 spilled for Nullable unbox"));

    // Unbox the object to the result local:
    //
    //  result._hasValue = true;
    //  result._value = MethodTableLookup(obj);
    //
    CORINFO_FIELD_HANDLE valueFldHnd    = info.compCompHnd->getFieldInClass(nullableCls, 1);
    CORINFO_CLASS_HANDLE valueStructCls = NO_CLASS_HANDLE;
    ClassLayout*         layout         = nullptr;

    CorInfoType corFldType = info.compCompHnd->getFieldType(valueFldHnd, &valueStructCls);
    var_types   valueType  = TypeHandleToVarType(corFldType, valueStructCls, &layout);

    static_assert(OFFSETOF__CORINFO_NullableOfT__hasValue == 0);
    unsigned hasValOffset = OFFSETOF__CORINFO_NullableOfT__hasValue;
    unsigned valueOffset  = info.compCompHnd->getFieldOffset(valueFldHnd);

    GenTree* boxedContentAddr =
        gtNewOperNode(GT_ADD, TYP_BYREF, gtCloneExpr(objClone), gtNewIconNode(TARGET_POINTER_SIZE, TYP_I_IMPL));
    // Load the boxed content from the object (op1):
    GenTree* boxedContent = gtNewLoadValueNode(valueType, layout, boxedContentAddr);

    // Now do two stores via a comma:
    GenTree* setHasValue = gtNewStoreLclFldNode(resultTmp, TYP_UBYTE, hasValOffset, gtNewIconNode(1));
    GenTree* setValue    = gtNewStoreLclFldNode(resultTmp, valueType, valueOffset, boxedContent);
    GenTree* unboxTree   = gtNewOperNode(GT_COMMA, TYP_VOID, setHasValue, setValue);

    // Fallback helper call
    // TODO: Mark as no-return when appropriate
    GenTreeCall* helperCall =
        gtNewHelperCallNode(CORINFO_HELP_UNBOX_NULLABLE, TYP_VOID, resultAddr, nullableClsNode, gtCloneExpr(objClone));

    // Nested QMARK - "obj->pMT == <boxed-type> ? unboxTree : helperCall"
    assert(unboxType != NO_CLASS_HANDLE);
    GenTree*      unboxTypeNode = gtNewIconEmbClsHndNode(unboxType);
    GenTree*      objMT         = gtNewMethodTableLookup(objClone);
    GenTree*      mtLookupCond  = gtNewOperNode(GT_NE, TYP_INT, objMT, unboxTypeNode);
    GenTreeColon* mtCheckColon  = gtNewColonNode(TYP_VOID, helperCall, unboxTree);
    GenTreeQmark* mtCheckQmark  = gtNewQmarkNode(TYP_VOID, mtLookupCond, mtCheckColon);
    mtCheckQmark->SetThenNodeLikelihood(0);

    // Zero initialize the result in case of "obj == null"
    GenTreeLclVar* zeroInitResultNode = gtNewStoreLclVarNode(resultTmp, gtNewIconNode(0));

    // Root condition - "obj == null ? zeroInitResultNode : mtCheckQmark"
    GenTree*      nullcheck      = gtNewOperNode(GT_NE, TYP_INT, obj, gtNewNull());
    GenTreeColon* nullCheckColon = gtNewColonNode(TYP_VOID, mtCheckQmark, zeroInitResultNode);
    GenTreeQmark* nullCheckQmark = gtNewQmarkNode(TYP_VOID, nullcheck, nullCheckColon);

    // Spill the root QMARK and return the result local
    impAppendTree(nullCheckQmark, CHECK_SPILL_ALL, impCurStmtDI);
    return gtNewLclvNode(resultTmp, TYP_STRUCT);
}

//------------------------------------------------------------------------
// impStoreNullableFields: create a Nullable<T> object and store
//    'hasValue' (always true) and the given value for 'value' field
//
// Arguments:
//    nullableCls - class handle for the Nullable<T> class
//    value       - value to store in 'value' field
//
// Return Value:
//    A local node representing the created Nullable<T> object
//
GenTree* Compiler::impStoreNullableFields(CORINFO_CLASS_HANDLE nullableCls, GenTree* value)
{
    assert(info.compCompHnd->isNullableType(nullableCls) == TypeCompareState::Must);

    CORINFO_FIELD_HANDLE valueFldHnd = info.compCompHnd->getFieldInClass(nullableCls, 1);

    // We still make some assumptions about the layout of Nullable<T> in JIT
    static_assert(OFFSETOF__CORINFO_NullableOfT__hasValue == 0);
    unsigned hasValOffset = OFFSETOF__CORINFO_NullableOfT__hasValue;
    unsigned valueOffset  = info.compCompHnd->getFieldOffset(valueFldHnd);

    // Define the resulting Nullable<T> local
    unsigned resultTmp = lvaGrabTemp(true DEBUGARG("Nullable<T> tmp"));
    lvaSetStruct(resultTmp, nullableCls, false);

    ClassLayout*         layout;
    CORINFO_CLASS_HANDLE valueStructCls;
    CorInfoType          corFldType = info.compCompHnd->getFieldType(valueFldHnd, &valueStructCls);
    var_types            valueType  = TypeHandleToVarType(corFldType, valueStructCls, &layout);

    // Now do two stores:
    GenTree* hasValueStore = gtNewStoreLclFldNode(resultTmp, TYP_UBYTE, hasValOffset, gtNewIconNode(1));
    GenTree* valueStore    = gtNewStoreLclFldNode(resultTmp, valueType, layout, valueOffset, value);

    // ABI handling for struct values
    if (varTypeIsStruct(valueStore))
    {
        valueStore = impStoreStruct(valueStore, CHECK_SPILL_ALL);
    }

    impAppendTree(hasValueStore, CHECK_SPILL_ALL, impCurStmtDI);
    impAppendTree(valueStore, CHECK_SPILL_ALL, impCurStmtDI);
    return gtNewLclvNode(resultTmp, TYP_STRUCT);
}

//------------------------------------------------------------------------
// impLoadNullableFields: get 'hasValue' and 'value' field loads for Nullable<T> object
//
// Arguments:
//    nullableObj - tree representing the Nullable<T> object
//    nullableCls - class handle for the Nullable<T> class
//    hasValueFld - pointer to store the 'hasValue' field load tree
//    valueFld    - pointer to store the 'value' field load tree
//
void Compiler::impLoadNullableFields(GenTree*             nullableObj,
                                     CORINFO_CLASS_HANDLE nullableCls,
                                     GenTree**            hasValueFld,
                                     GenTree**            valueFld)
{
    assert(info.compCompHnd->isNullableType(nullableCls) == TypeCompareState::Must);

    CORINFO_FIELD_HANDLE valueFldHnd = info.compCompHnd->getFieldInClass(nullableCls, 1);

    ClassLayout*         valueLayout;
    CORINFO_CLASS_HANDLE valueStructCls;
    CorInfoType          corFldType = info.compCompHnd->getFieldType(valueFldHnd, &valueStructCls);
    var_types            valueType  = TypeHandleToVarType(corFldType, valueStructCls, &valueLayout);

    static_assert(OFFSETOF__CORINFO_NullableOfT__hasValue == 0);
    unsigned hasValOffset = OFFSETOF__CORINFO_NullableOfT__hasValue;
    unsigned valueOffset  = info.compCompHnd->getFieldOffset(valueFldHnd);

    unsigned objTmp;
    if (!nullableObj->OperIs(GT_LCL_VAR))
    {
        objTmp = lvaGrabTemp(true DEBUGARG("Nullable<T> tmp"));
        impStoreToTemp(objTmp, nullableObj, CHECK_SPILL_ALL);
    }
    else
    {
        objTmp = nullableObj->AsLclVarCommon()->GetLclNum();
    }

    *hasValueFld = gtNewLclFldNode(objTmp, TYP_UBYTE, hasValOffset);
    *valueFld    = gtNewLclFldNode(objTmp, valueType, valueOffset, valueLayout);
}

//------------------------------------------------------------------------
// impBoxPatternMatch: match and import common box idioms
//
// Arguments:
//   pResolvedToken - resolved token from the box operation
//   codeAddr - position in IL stream after the box instruction
//   codeEndp - end of IL stream
//   opts - dictate pattern matching behavior
//
// Return Value:
//   Number of IL bytes matched and imported, -1 otherwise
//
// Notes:
//   pResolvedToken is known to be a value type; ref type boxing
//   is handled in the CEE_BOX clause.

int Compiler::impBoxPatternMatch(CORINFO_RESOLVED_TOKEN* pResolvedToken,
                                 const BYTE*             codeAddr,
                                 const BYTE*             codeEndp,
                                 BoxPatterns             opts)
{
    if (codeAddr >= codeEndp)
    {
        return -1;
    }

    // Pops the Nullable<T> from the stack and returns "hasValue != 0" (i.e. "box(nullable) != null"),
    // or "hasValue == 0" for GT_EQ.
    auto popNullableHasValue = [this](genTreeOps oper = GT_NE) -> GenTree* {
        GenTreeFlags indirFlags = GTF_EMPTY;
        GenTree* addr = impGetNodeAddr(impPopStack().val, CHECK_SPILL_ALL, GTF_IND_MUST_PRESERVE_FLAGS, &indirFlags);
        static_assert(OFFSETOF__CORINFO_NullableOfT__hasValue == 0);
        return gtNewOperNode(oper, TYP_INT, gtNewIndir(TYP_UBYTE, addr, indirFlags), gtNewIconNode(0));
    };

    switch (codeAddr[0])
    {
        case CEE_UNBOX_ANY:
            // box + unbox.any
            if (codeAddr + 1 + sizeof(mdToken) <= codeEndp)
            {
                if (opts == BoxPatterns::MakeInlineObservation)
                {
                    compInlineResult->Note(InlineObservation::CALLEE_FOLDABLE_BOX);
                    return 1 + sizeof(mdToken);
                }

                CORINFO_RESOLVED_TOKEN unboxResolvedToken;

                impResolveToken(codeAddr + 1, &unboxResolvedToken, CORINFO_TOKENKIND_Class);

                // See if the resolved tokens describe types that are equal.
                const TypeCompareState compare =
                    info.compCompHnd->compareTypesForEquality(unboxResolvedToken.hClass, pResolvedToken->hClass);

                bool optimize = false;

                // If so, box/unbox.any is a nop.
                if (compare == TypeCompareState::Must)
                {
                    optimize = true;
                }
                else if (compare == TypeCompareState::MustNot)
                {
                    // An attempt to catch cases where we mix enums and primitives, e.g.:
                    //   (IntEnum)(object)myInt
                    //   (byte)(object)myByteEnum
                    //
                    CorInfoType typ = info.compCompHnd->getTypeForPrimitiveValueClass(unboxResolvedToken.hClass);
                    if ((typ >= CORINFO_TYPE_BYTE) && (typ <= CORINFO_TYPE_ULONG) &&
                        (info.compCompHnd->getTypeForPrimitiveValueClass(pResolvedToken->hClass) == typ))
                    {
                        optimize = true;
                    }
                    //
                    // Also, try to optimize (T)(object)nullableT
                    //
                    else if (!eeIsSharedInst(unboxResolvedToken.hClass) &&
                             (info.compCompHnd->isNullableType(pResolvedToken->hClass) == TypeCompareState::Must) &&
                             (info.compCompHnd->getTypeForBox(pResolvedToken->hClass) == unboxResolvedToken.hClass))
                    {
                        GenTree* hasValueFldTree;
                        GenTree* valueFldTree;
                        impLoadNullableFields(impPopStack().val, pResolvedToken->hClass, &hasValueFldTree,
                                              &valueFldTree);

                        // Push "hasValue == 0 ? throw new NullReferenceException() : NOP" qmark
                        GenTree*      fallback = gtNewHelperCallNode(CORINFO_HELP_THROWNULLREF, TYP_VOID);
                        GenTree*      cond     = gtNewOperNode(GT_EQ, TYP_INT, hasValueFldTree, gtNewIconNode(0));
                        GenTreeColon* colon    = gtNewColonNode(TYP_VOID, fallback, gtNewNothingNode());
                        GenTree*      qmark    = gtNewQmarkNode(TYP_VOID, cond, colon);
                        impAppendTree(qmark, CHECK_SPILL_ALL, impCurStmtDI);

                        // Now push the value field
                        impPushOnStack(valueFldTree, typeInfo(valueFldTree->TypeGet()));
                        optimize = true;
                    }
                    //
                    // Vice versa, try to optimize (T?)(object)nonNullableT
                    //
                    else if (!eeIsSharedInst(pResolvedToken->hClass) &&
                             (info.compCompHnd->isNullableType(unboxResolvedToken.hClass) == TypeCompareState::Must) &&
                             (info.compCompHnd->getTypeForBox(unboxResolvedToken.hClass) == pResolvedToken->hClass))
                    {
                        GenTree* result = impStoreNullableFields(unboxResolvedToken.hClass, impPopStack().val);
                        impPushOnStack(result, typeInfo(result->TypeGet()));
                        optimize = true;
                    }
                }

                if (optimize)
                {
                    JITDUMP("\n Importing BOX; UNBOX.ANY as NOP\n");
                    // Skip the next unbox.any instruction
                    return 1 + sizeof(mdToken);
                }
            }
            break;

        case CEE_BRTRUE:
        case CEE_BRTRUE_S:
        case CEE_BRFALSE:
        case CEE_BRFALSE_S:
            // box + br_true/false
            if ((codeAddr + ((codeAddr[0] >= CEE_BRFALSE) ? 5 : 2)) <= codeEndp)
            {
                if (opts == BoxPatterns::MakeInlineObservation)
                {
                    compInlineResult->Note(InlineObservation::CALLEE_FOLDABLE_BOX);
                    return 0;
                }

                if ((opts == BoxPatterns::IsByRefLike) ||
                    (info.compCompHnd->getBoxHelper(pResolvedToken->hClass) == CORINFO_HELP_BOX))
                {
                    JITDUMP("\n Importing BOX; BR_TRUE/FALSE as constant\n")

                    impSpillSideEffects(false, CHECK_SPILL_ALL DEBUGARG("spilling side-effects"));
                    impPopStack();
                    impPushOnStack(gtNewTrue(), typeInfo(TYP_INT));
                    return 0;
                }

                if (info.compCompHnd->getBoxHelper(pResolvedToken->hClass) == CORINFO_HELP_BOX_NULLABLE)
                {
                    JITDUMP("\n Importing BOX; BR_TRUE/FALSE as nullableVT.hasValue\n")
                    impPushOnStack(popNullableHasValue(), typeInfo(TYP_INT));
                    return 0;
                }
            }
            break;

        case CEE_LDNULL:
            // box + ldnull + ceq/cgt.un
            if ((opts != BoxPatterns::IsByRefLike) && (codeAddr + 3 <= codeEndp))
            {
                const OPCODE cmpOpcode = impGetNonPrefixOpcode(codeAddr + 1, codeEndp);
                if ((cmpOpcode != CEE_CEQ) && (cmpOpcode != CEE_CGT_UN))
                {
                    break;
                }

                if (opts == BoxPatterns::MakeInlineObservation)
                {
                    // Don't skip the IL: the scan doesn't know block boundaries here.
                    compInlineResult->Note(InlineObservation::CALLEE_FOLDABLE_BOX);
                    return 0;
                }

                const CorInfoHelpFunc boxHelper = info.compCompHnd->getBoxHelper(pResolvedToken->hClass);
                if (boxHelper == CORINFO_HELP_BOX)
                {
                    JITDUMP("\n Importing BOX; LDNULL; CEQ/CGT_UN as constant\n")
                    impSpillSideEffects(false, CHECK_SPILL_ALL DEBUGARG("spilling side-effects"));
                    impPopStack();
                    impPushOnStack(gtNewIconNode((cmpOpcode == CEE_CEQ) ? 0 : 1), typeInfo(TYP_INT));
                    return 3;
                }

                if (boxHelper == CORINFO_HELP_BOX_NULLABLE)
                {
                    JITDUMP("\n Importing BOX; LDNULL; CEQ/CGT_UN as nullableVT.hasValue\n")
                    impPushOnStack(popNullableHasValue((cmpOpcode == CEE_CEQ) ? GT_EQ : GT_NE), typeInfo(TYP_INT));
                    return 3;
                }
            }
            break;

        case CEE_ISINST:
            if (codeAddr + 1 + sizeof(mdToken) + 1 <= codeEndp)
            {
                // First, let's see if we can fold BOX+ISINST to just null if ISINST is known to return null
                // for the given argument. Don't make inline observations for this case.
                if ((opts == BoxPatterns::None) &&
                    (info.compCompHnd->getBoxHelper(pResolvedToken->hClass) == CORINFO_HELP_BOX))
                {
                    CORINFO_RESOLVED_TOKEN isInstTok;
                    impResolveToken(codeAddr + 1, &isInstTok, CORINFO_TOKENKIND_Casting);
                    if (info.compCompHnd->compareTypesForCast(pResolvedToken->hClass, isInstTok.hClass) ==
                        TypeCompareState::MustNot)
                    {
                        JITDUMP("\n Importing BOX; ISINST; as null\n");

                        impSpillSideEffects(false, CHECK_SPILL_ALL DEBUGARG("spilling side-effects"));
                        impPopStack();
                        impPushOnStack(gtNewNull(), typeInfo(TYP_REF));
                        return 1 + sizeof(mdToken);
                    }
                }

                const BYTE*  nextCodeAddr = codeAddr + 1 + sizeof(mdToken);
                const OPCODE nextOpcode   = impGetNonPrefixOpcode(nextCodeAddr, codeEndp);
                switch (nextOpcode)
                {
                    // box + isinst + br_true/false
                    case CEE_BRTRUE:
                    case CEE_BRTRUE_S:
                    case CEE_BRFALSE:
                    case CEE_BRFALSE_S:
                    case CEE_LDNULL:
                    {
                        // "ldnull + cgt_un" is used when BOX+ISINST is not fed into a branch, e.g.:
                        //
                        //   if (obj is string) {        <--- box + isinst + br_true
                        //
                        //   bool b = obj is string;     <--- box + isinst + ldnull + cgt_un
                        //
                        //   bool b = obj is not string; <--- box + isinst + ldnull + cgt_un + ldc.i4.0 + ceq
                        //

                        // For br_true/false, we'll only replace "box + isinst" to a boolean
                        int returnToken = 1 + sizeof(mdToken);
                        if (nextOpcode == CEE_LDNULL)
                        {
                            // for ldnull case, we'll replace the whole "box + isinst + ldnull + cgt_un" sequence
                            returnToken = 4 + sizeof(mdToken);
                            if ((opts == BoxPatterns::IsByRefLike) ||
                                (impGetNonPrefixOpcode(nextCodeAddr + 1, codeEndp) != CEE_CGT_UN))
                            {
                                break;
                            }
                        }

                        if (opts == BoxPatterns::MakeInlineObservation)
                        {
                            compInlineResult->Note(InlineObservation::CALLEE_FOLDABLE_BOX);
                            return returnToken;
                        }

                        CorInfoHelpFunc foldAsHelper;
                        if (opts == BoxPatterns::IsByRefLike)
                        {
                            // Treat ByRefLike types as if they were regular boxing operations
                            // so they can be elided.
                            foldAsHelper = CORINFO_HELP_BOX;
                        }
                        else
                        {
                            foldAsHelper = info.compCompHnd->getBoxHelper(pResolvedToken->hClass);
                        }

                        if (foldAsHelper == CORINFO_HELP_BOX)
                        {
                            CORINFO_RESOLVED_TOKEN isInstResolvedToken;

                            impResolveToken(codeAddr + 1, &isInstResolvedToken, CORINFO_TOKENKIND_Casting);

                            TypeCompareState castResult =
                                info.compCompHnd->compareTypesForCast(pResolvedToken->hClass,
                                                                      isInstResolvedToken.hClass);

                            if (castResult != TypeCompareState::May)
                            {
                                JITDUMP("\n Importing BOX; ISINST; BR_TRUE/FALSE as constant\n");

                                impSpillSideEffects(false, CHECK_SPILL_ALL DEBUGARG("spilling side-effects"));
                                impPopStack();
                                impPushOnStack(gtNewIconNode((castResult == TypeCompareState::Must) ? 1 : 0),
                                               typeInfo(TYP_INT));
                                return returnToken;
                            }
                        }
                        else if ((foldAsHelper == CORINFO_HELP_BOX_NULLABLE) &&
                                 ((impStackTop().val->gtFlags & GTF_SIDE_EFFECT) == 0))
                        {
                            // For nullable we're going to fold it to "ldfld hasValue + brtrue/brfalse" or
                            // "ldc.i4.0 + brtrue/brfalse" in case if the underlying type is not castable to
                            // the target type.
                            CORINFO_RESOLVED_TOKEN isInstResolvedToken;
                            impResolveToken(codeAddr + 1, &isInstResolvedToken, CORINFO_TOKENKIND_Casting);

                            CORINFO_CLASS_HANDLE nullableCls   = pResolvedToken->hClass;
                            CORINFO_CLASS_HANDLE underlyingCls = info.compCompHnd->getTypeForBox(nullableCls);

                            TypeCompareState castResult =
                                info.compCompHnd->compareTypesForCast(underlyingCls, isInstResolvedToken.hClass);

                            if (castResult == TypeCompareState::Must)
                            {
                                impPushOnStack(popNullableHasValue(), typeInfo(TYP_INT));

                                JITDUMP("\n Importing BOX; ISINST; BR_TRUE/FALSE as nullableVT.hasValue\n");
                                return returnToken;
                            }
                            else if (castResult == TypeCompareState::MustNot)
                            {
                                impPopStack();
                                impPushOnStack(gtNewIconNode(0), typeInfo(TYP_INT));
                                JITDUMP("\n Importing BOX; ISINST; BR_TRUE/FALSE as constant (false)\n");
                                return returnToken;
                            }
                        }
                    }
                    break;

                    // box + isinst + unbox.any
                    case CEE_UNBOX_ANY:
                    {
                        if (opts == BoxPatterns::MakeInlineObservation)
                        {
                            compInlineResult->Note(InlineObservation::CALLEE_FOLDABLE_BOX);
                            return 2 + sizeof(mdToken) * 2;
                        }

                        // See if the resolved tokens in box, isinst and unbox.any describe types that are equal.
                        CORINFO_RESOLVED_TOKEN isinstResolvedToken = {};
                        impResolveToken(codeAddr + 1, &isinstResolvedToken, CORINFO_TOKENKIND_Class);

                        if (info.compCompHnd->compareTypesForEquality(isinstResolvedToken.hClass,
                                                                      pResolvedToken->hClass) == TypeCompareState::Must)
                        {
                            CORINFO_RESOLVED_TOKEN unboxResolvedToken = {};
                            impResolveToken(nextCodeAddr + 1, &unboxResolvedToken, CORINFO_TOKENKIND_Class);

                            // If so, box + isinst + unbox.any is a nop.
                            if (info.compCompHnd->compareTypesForEquality(unboxResolvedToken.hClass,
                                                                          pResolvedToken->hClass) ==
                                TypeCompareState::Must)
                            {
                                JITDUMP("\n Importing BOX; ISINST, UNBOX.ANY as NOP\n");
                                return 2 + sizeof(mdToken) * 2;
                            }
                        }
                    }
                    break;

                    default:
                        break;
                }
            }
            break;

        default:
            break;
    }

    return -1;
}

//------------------------------------------------------------------------
// impImportAndPushBoxForNullable: import a "box Nullable<>" as an inlined sequence:
//    arg._hasValue == 0 ?
//      null :
//      (lcl = allocobj; *(lcl + sizeof(void*)) = arg._value; lcl)
//
// Arguments:
//   pResolvedToken - resolved token from the box operation
//
// Return Value:
//   true if inlined, false otherwise.
//
bool Compiler::impImportAndPushBoxForNullable(CORINFO_RESOLVED_TOKEN* pResolvedToken)
{
    CORINFO_CLASS_HANDLE nullableCls = pResolvedToken->hClass;
    assert(info.compCompHnd->getBoxHelper(nullableCls) == CORINFO_HELP_BOX_NULLABLE);

    if (opts.OptimizationDisabled() || compCurBB->isRunRarely())
    {
        return false;
    }

    if (eeIsSharedInst(nullableCls))
    {
        // TODO-CQ: Enable the optimization for shared generics.
        return false;
    }

    GenTree* nullableObj = impPopStack().val;

    // Decompose the Nullable<> arg into _hasValue and _value fields
    // and calculate the type and layout of the 'value' field
    //
    // Boxing allows the "initclass" flag, but not volatile/unaligned flags
    GenTreeFlags indirFlags = GTF_EMPTY;
    nullableObj             = impGetNodeAddr(nullableObj, CHECK_SPILL_ALL, GTF_IND_INITCLASS, &indirFlags);
    GenTree* nullableObjClone;
    nullableObj = impCloneExpr(nullableObj, &nullableObjClone, CHECK_SPILL_ALL, nullptr DEBUGARG("nullable obj clone"));

    CORINFO_FIELD_HANDLE valueFldHnd    = info.compCompHnd->getFieldInClass(nullableCls, 1);
    CORINFO_CLASS_HANDLE valueStructCls = NO_CLASS_HANDLE;
    static_assert(OFFSETOF__CORINFO_NullableOfT__hasValue == 0);
    unsigned     cnsValueOffset = info.compCompHnd->getFieldOffset(valueFldHnd);
    ClassLayout* layout         = nullptr;
    CorInfoType  corFldType     = info.compCompHnd->getFieldType(valueFldHnd, &valueStructCls);
    var_types    valueType      = TypeHandleToVarType(corFldType, valueStructCls, &layout);
    GenTree*     valueOffset    = gtNewIconNode(cnsValueOffset, TYP_I_IMPL);
    GenTree*     valueAddr      = gtNewOperNode(GT_ADD, TYP_BYREF, nullableObjClone, valueOffset);
    GenTree*     value          = gtNewLoadValueNode(valueType, layout, valueAddr, indirFlags);
    GenTree*     hasValue       = gtNewLoadValueNode(TYP_UBYTE, nullptr, nullableObj, indirFlags);

    // Create the allocation node for the box
    //
    CORINFO_CLASS_HANDLE typeToBox = info.compCompHnd->getTypeForBox(nullableCls);
    GenTreeAllocObj*     allocObj;
    if (IsReadyToRun())
    {
        // R2R can't embed arbitrary class handles; allocate via a token for the underlying type instead.
        CORINFO_RESOLVED_TOKEN boxedToken = *pResolvedToken;
        boxedToken.hClass                 = typeToBox;
        allocObj                          = gtNewAllocObjNode(&boxedToken, info.compMethodHnd, /* useParent */ false);
    }
    else
    {
        bool            hasSideEffects;
        CorInfoHelpFunc helperTemp   = info.compCompHnd->getNewHelper(typeToBox, &hasSideEffects);
        GenTree*        typeToBoxHnd = gtNewIconEmbClsHndNode(typeToBox);
        allocObj                     = gtNewAllocObjNode(helperTemp, hasSideEffects, typeToBox, TYP_REF, typeToBoxHnd);
    }

    // Now we need to copy value into the allocated box
    //
    unsigned   objLclNum  = lvaGrabTemp(true DEBUGARG("obj nullable box"));
    GenTree*   storeAlloc = gtNewTempStore(objLclNum, allocObj);
    GenTree*   objLcl     = gtNewLclvNode(objLclNum, TYP_REF);
    GenTree*   pOffset    = gtNewIconNode(TARGET_POINTER_SIZE, TYP_I_IMPL);
    GenTreeOp* dataPtr    = gtNewOperNode(GT_ADD, TYP_BYREF, gtCloneExpr(objLcl), pOffset);
    GenTree*   storeData  = gtNewStoreValueNode(valueType, layout, dataPtr, gtCloneExpr(value), GTF_IND_NONFAULTING);

    // Wrap it all in two commas, it will look like:
    //   lcl = allocobj
    //   *(lcl + sizeof(void*)) = value
    //   lcl
    //
    GenTreeOp* copyData  = gtNewOperNode(GT_COMMA, TYP_REF, storeData, gtCloneExpr(objLcl));
    GenTreeOp* allocRoot = gtNewOperNode(GT_COMMA, TYP_REF, storeAlloc, copyData);

    // QMARK expansion will propagate block flags properly.
    compCurBB->SetFlags(BBF_HAS_NEWOBJ);
    optMethodFlags |= OMF_HAS_NEWOBJ | OMF_HAS_EARLY_QMARKS;

    GenTreeOp*    cond  = gtNewOperNode(GT_EQ, TYP_INT, hasValue, gtNewIconNode(0));
    GenTreeColon* colon = gtNewColonNode(TYP_REF, gtNewNull(), allocRoot);
    GenTreeQmark* qmark = gtNewQmarkNode(TYP_REF, cond, colon);

    // We have to expand early since GT_ALLOCOBJ must be a top-level statement
    qmark->SetEarlyExpandableQmark();

    // QMARK has to be a top-level statement
    const unsigned result = lvaGrabTemp(true DEBUGARG("spilling qmarkNullableBox"));
    impStoreToTemp(result, qmark, CHECK_SPILL_ALL);
    lvaSetClass(result, typeToBox, true);
    lvaSetClass(objLclNum, typeToBox, true);
    impPushOnStack(gtNewLclvNode(result, TYP_REF), typeInfo(typeToBox));

    JITDUMP(" inlined BOX(%s) as QMARK allocating box and copying fields:\n", eeGetClassName(nullableCls));
    DISPTREE(qmark);
    JITDUMP("\n");
    return true;
}

//------------------------------------------------------------------------
// impImportAndPushBox: build and import a value-type box
//
// Arguments:
//   pResolvedToken - resolved token from the box operation
//
// Return Value:
//   None.
//
// Side Effects:
//   The value to be boxed is popped from the stack, and a tree for
//   the boxed value is pushed. This method may create upstream
//   statements, spill side effecting trees, and create new temps.
//
//   If importing an inlinee, we may also discover the inline must
//   fail. If so there is no new value pushed on the stack. Callers
//   should use CompDoNotInline after calling this method to see if
//   ongoing importation should be aborted.
//
// Notes:
//   Boxing of ref classes results in the same value as the value on
//   the top of the stack, so is handled inline in impImportBlockCode
//   for the CEE_BOX case. Only value or primitive type boxes make it
//   here.
//
//   Boxing for nullable types is done via a helper call; boxing
//   of other value types is expanded inline or handled via helper
//   call, depending on the jit's codegen mode.
//
//   When the jit is operating in size and time constrained modes,
//   using a helper call here can save jit time and code size. But it
//   also may inhibit cleanup optimizations that could have also had a
//   even greater benefit effect on code size and jit time. An optimal
//   strategy may need to peek ahead and see if it is easy to tell how
//   the box is being used. For now, we defer.

void Compiler::impImportAndPushBox(CORINFO_RESOLVED_TOKEN* pResolvedToken)
{
    // Spill any special side effects
    impSpillSpecialSideEff();

    // In async methods, if the value to box contains an async call, we need to spill it
    // before popping it from the stack. This is because we will later create a byref
    // destination (box temp + offset) for storing the value, and we cannot have a
    // byref live across an async call.
    if (gtTreeContainsAsyncCall(impStackTop().val))
    {
        impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("async box with call"));
    }

    // Look at what helper we should use.
    CorInfoHelpFunc boxHelper = info.compCompHnd->getBoxHelper(pResolvedToken->hClass);

    // Expand nullable boxes inline in optimized code in hot paths, it's slightly different from
    // other expansions since we have to use QMARK to return null for nullables with no value.
    //
    //  obj = nullable._hasValue == 0 ? null : (boxed underlying value)
    //
    if ((boxHelper == CORINFO_HELP_BOX_NULLABLE) && impImportAndPushBoxForNullable(pResolvedToken))
    {
        return;
    }

    // Get get the expression to box from the stack.
    GenTree*   op1       = nullptr;
    GenTree*   op2       = nullptr;
    StackEntry se        = impPopStack();
    GenTree*   exprToBox = se.val;

    // Determine what expansion to prefer.
    //
    // In size/time/debuggable constrained modes, the helper call
    // expansion for box is generally smaller and is preferred, unless
    // the value to box is a struct that comes from a call. In that
    // case the call can construct its return value directly into the
    // box payload, saving possibly some up-front zeroing.
    //
    // Currently primitive type boxes always get inline expanded. We may
    // want to do the same for small structs if they don't come from
    // calls and don't have GC pointers, since explicitly copying such
    // structs is cheap.
    JITDUMP("\nCompiler::impImportAndPushBox -- handling BOX(value class) via");
    bool canExpandInline = (boxHelper == CORINFO_HELP_BOX);
    bool optForSize      = !exprToBox->IsCall() && varTypeIsStruct(exprToBox) && opts.OptimizationDisabled();
    bool expandInline    = canExpandInline && !optForSize;

    if (expandInline)
    {
        JITDUMP(" inline allocate/copy sequence\n");

        // we are doing 'normal' boxing.  This means that we can inline the box operation
        // Box(expr) gets morphed into
        // temp = new(clsHnd)
        // cpobj(temp+4, expr, clsHnd)
        // push temp
        // The code paths differ slightly below for structs and primitives because
        // "cpobj" differs in these cases.  In one case you get
        //    impStoreStructPtr(temp+4, expr, clsHnd)
        // and the other you get
        //    *(temp+4) = expr

        // For minopts/debug code, try and minimize the total number
        // of box temps by reusing an existing temp when possible. However,
        bool shareBoxedTemps = opts.OptimizationDisabled();

        // Avoid sharing in some tier 0 cases to, potentially, avoid boxing in Enum.HasFlag.
        if (shareBoxedTemps && varTypeIsIntegral(exprToBox) && !lvaHaveManyLocals() &&
            (info.compCompHnd->isEnum(pResolvedToken->hClass, nullptr) == TypeCompareState::Must))
        {
            shareBoxedTemps = false;
        }

        if (shareBoxedTemps)
        {
            // For minopts/debug code, try and minimize the total number
            // of box temps by reusing an existing temp when possible.
            if (impBoxTempInUse || impBoxTemp == BAD_VAR_NUM)
            {
                impBoxTemp = lvaGrabTemp(true DEBUGARG("Reusable Box Helper"));
            }
        }
        else
        {
            // When optimizing, use a new temp for each box operation
            // since we then know the exact class of the box temp.
            impBoxTemp                       = lvaGrabTemp(true DEBUGARG("Single-def Box Helper"));
            lvaTable[impBoxTemp].lvType      = TYP_REF;
            lvaTable[impBoxTemp].lvSingleDef = 1;
            JITDUMP("Marking V%02u as a single def local\n", impBoxTemp);
            const bool isExact = true;
            lvaSetClass(impBoxTemp, pResolvedToken->hClass, isExact);
        }

        // needs to stay in use until this box expression is appended
        // some other node.  We approximate this by keeping it alive until
        // the opcode stack becomes empty
        impBoxTempInUse = true;

        // Remember the current last statement in case we need to move
        // a range of statements to ensure the box temp is initialized
        // before it's used.
        //
        Statement* const cursor = impLastStmt;

        const bool useParent = false;
        op1                  = gtNewAllocObjNode(pResolvedToken, info.compMethodHnd, useParent);
        if (op1 == nullptr)
        {
            // If we fail to create the newobj node, we must be inlining
            // and have run across a type we can't describe.
            //
            assert(compDonotInline());
            return;
        }

        // Remember that this basic block contains 'new' of an object,
        // and so does this method
        //
        compCurBB->SetFlags(BBF_HAS_NEWOBJ);
        optMethodFlags |= OMF_HAS_NEWOBJ;

        // Assign the boxed object to the box temp.
        //
        GenTree*   allocBoxStore = gtNewTempStore(impBoxTemp, op1);
        Statement* allocBoxStmt  = impAppendTree(allocBoxStore, CHECK_SPILL_NONE, impCurStmtDI);

        // If the exprToBox is a call that returns its value via a ret buf arg,
        // move the store statement(s) before the call (which must be a top level tree).
        //
        // We do this because impStoreStructPtr (invoked below) will
        // back-substitute into a call when it sees a GT_RET_EXPR and the call
        // has a hidden buffer pointer, So we need to reorder things to avoid
        // creating out-of-sequence IR.
        //
        if (varTypeIsStruct(exprToBox) && exprToBox->OperIs(GT_RET_EXPR))
        {
            GenTreeCall* const call = exprToBox->AsRetExpr()->gtInlineCandidate->AsCall();

            // If the call was flagged for possible enumerator cloning, flag the allocation as well.
            //
            if (compIsForInlining() && hasImpEnumeratorGdvLocalMap())
            {
                NodeToUnsignedMap* const map           = getImpEnumeratorGdvLocalMap();
                unsigned                 enumeratorLcl = BAD_VAR_NUM;
                GenTreeCall* const       call          = impInlineInfo->iciCall;
                if (map->Lookup(call, &enumeratorLcl))
                {
                    JITDUMP("Flagging [%06u] for enumerator cloning via V%02u\n", dspTreeID(op1), enumeratorLcl);
                    map->Remove(call);
                    map->Set(op1, enumeratorLcl);
                }
            }

            if (call->ShouldHaveRetBufArg())
            {
                JITDUMP("Must insert newobj stmts for box before call [%06u]\n", dspTreeID(call));

                // Walk back through the statements in this block, looking for the one
                // that has this call as the root node.
                //
                // Because gtNewTempStore (above) may have added statements that
                // feed into the actual store we need to move this set of added
                // statements as a group.
                //
                // Note boxed allocations are side-effect free (no com or finalizer) so
                // our only worries here are (correctness) not overlapping the box temp
                // lifetime and (perf) stretching the temp lifetime across the inlinee
                // body.
                //
                // Since this is an inline candidate, we must be optimizing, and so we have
                // a unique box temp per call. So no worries about overlap.
                //
                assert(!opts.OptimizationDisabled());

                // Lifetime stretching could addressed with some extra cleverness--sinking
                // the allocation back down to just before the copy, once we figure out
                // where the copy is. We defer for now.
                //
                Statement* insertBeforeStmt = cursor;
                noway_assert(insertBeforeStmt != nullptr);

                while (true)
                {
                    if (insertBeforeStmt->GetRootNode() == call)
                    {
                        break;
                    }

                    // If we've searched all the statements in the block and failed to
                    // find the call, then something's wrong.
                    //
                    noway_assert(insertBeforeStmt != impStmtList);

                    insertBeforeStmt = insertBeforeStmt->GetPrevStmt();
                }

                // Found the call. Move the statements comprising the store.
                //
                JITDUMP("Moving " FMT_STMT "..." FMT_STMT " before " FMT_STMT "\n", cursor->GetNextStmt()->GetID(),
                        allocBoxStmt->GetID(), insertBeforeStmt->GetID());
                assert(allocBoxStmt == impLastStmt);
                do
                {
                    Statement* movingStmt = impExtractLastStmt();
                    impInsertStmtBefore(movingStmt, insertBeforeStmt);
                    insertBeforeStmt = movingStmt;
                } while (impLastStmt != cursor);
            }
        }

        // Create a pointer to the box payload in op1.
        //
        op1 = gtNewLclvNode(impBoxTemp, TYP_REF);
        op2 = gtNewIconNode(TARGET_POINTER_SIZE, TYP_I_IMPL);
        op1 = gtNewOperNode(GT_ADD, TYP_BYREF, op1, op2);

        // Copy from the exprToBox to the box payload.
        //
        if (varTypeIsStruct(exprToBox))
        {
            op1 = impStoreStructPtr(op1, exprToBox, CHECK_SPILL_ALL);
        }
        else
        {
            var_types lclTyp = exprToBox->TypeGet();
            if (lclTyp == TYP_BYREF)
            {
                lclTyp = TYP_I_IMPL;
            }
            CorInfoType jitType = info.compCompHnd->asCorInfoType(pResolvedToken->hClass);
            if (impIsPrimitive(jitType))
            {
                lclTyp = JITtype2varType(jitType);
            }

            var_types srcTyp = exprToBox->TypeGet();
            var_types dstTyp = lclTyp;

            // We allow float <-> double mismatches and implicit truncation for small types.
            assert((genActualType(srcTyp) == genActualType(dstTyp)) ||
                   (varTypeIsFloating(srcTyp) == varTypeIsFloating(dstTyp)));

            // Note regarding small types.
            // We are going to store to the box here via an indirection, so the cast added below is
            // redundant, since the store has an implicit truncation semantic. The reason we still
            // add this cast is so that the code which deals with GT_BOX optimizations does not have
            // to account for this implicit truncation (e. g. understand that BOX<byte>(0xFF + 1) is
            // actually BOX<byte>(0) or deal with signedness mismatch and other GT_CAST complexities).
            if (srcTyp != dstTyp)
            {
                exprToBox = gtNewCastNode(genActualType(dstTyp), exprToBox, false, dstTyp);
            }

            op1 = gtNewStoreIndNode(dstTyp, op1, exprToBox, GTF_IND_NONFAULTING);
        }

        // Spill eval stack to flush out any pending side effects.
        impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("impImportAndPushBox"));

        // Set up this copy as a second store.
        Statement* copyStmt = impAppendTree(op1, CHECK_SPILL_NONE, impCurStmtDI);

        op1 = gtNewLclvNode(impBoxTemp, TYP_REF);

        // Record that this is a "box" node and keep track of the matching parts.
        // We can use this information to optimise several cases:
        //    "box(x) == null" --> false
        //    "(box(x)).CallAnInterfaceMethod(...)" --> "(&x).CallAValueTypeMethod"
        //    "(box(x)).CallAnObjectMethod(...)" --> "(&x).CallAValueTypeMethod"
        op1 = new (this, GT_BOX) GenTreeBox(TYP_REF, op1, allocBoxStmt, copyStmt);
        assert(allocBoxStore->OperIs(GT_STORE_LCL_VAR));
    }
    else
    {
        // Don't optimize, just call the helper and be done with it.
        JITDUMP(" helper call because: %s\n", canExpandInline ? "optimizing for size" : "nullable");

        op2 = impTokenToHandle(pResolvedToken);
        if (op2 == nullptr)
        {
            // We must be backing out of an inline.
            assert(compDonotInline());
            return;
        }

        // Boxing helpers allow the "initclass" indir flag, but not volatile/unaligned flags
        GenTreeFlags indirFlags = GTF_EMPTY;
        op1                     = gtNewHelperCallNode(boxHelper, TYP_REF, op2,
                                                      impGetNodeAddr(exprToBox, CHECK_SPILL_ALL, GTF_IND_INITCLASS, &indirFlags));
    }

    /* Push the result back on the stack, */
    /* even if clsHnd is a value class we want the TYP_REF */
    typeInfo tiRetVal = typeInfo(info.compCompHnd->getTypeForBox(pResolvedToken->hClass));
    impPushOnStack(op1, tiRetVal);
}

//------------------------------------------------------------------------
// impImportNewObjArray: Build and import `new` of multi-dimensional array
//
// Arguments:
//    pResolvedToken - The CORINFO_RESOLVED_TOKEN that has been initialized
//                     by a call to CEEInfo::resolveToken().
//    pCallInfo - The CORINFO_CALL_INFO that has been initialized
//                by a call to CEEInfo::getCallInfo().
//
// Assumptions:
//    The multi-dimensional array constructor arguments (array dimensions) are
//    pushed on the IL stack on entry to this method.
//
// Notes:
//    Multi-dimensional array constructors are imported as calls to a JIT
//    helper, not as regular calls.
//
void Compiler::impImportNewObjArray(CORINFO_RESOLVED_TOKEN* pResolvedToken, CORINFO_CALL_INFO* pCallInfo)
{
    GenTree* classHandle = impParentClassTokenToHandle(pResolvedToken);
    if (classHandle == nullptr)
    { // compDonotInline()
        return;
    }

    assert(pCallInfo->sig.numArgs);

    GenTree* node;

    unsigned dimensionsSize = pCallInfo->sig.numArgs * sizeof(INT32);
    // Reuse the temp used to pass the array dimensions to avoid bloating
    // the stack frame in case there are multiple calls to multi-dim array
    // constructors within a single method.
    if (lvaNewObjArrayArgs == BAD_VAR_NUM)
    {
        lvaNewObjArrayArgs = lvaGrabTemp(false DEBUGARG("NewObjArrayArgs"));
        lvaSetStruct(lvaNewObjArrayArgs, typGetBlkLayout(dimensionsSize), false);
    }

    // Use a new temp if the current one is too small. Growing the existing temp would make earlier
    // full-width stores partial definitions after they have already been created.
    if (dimensionsSize > lvaTable[lvaNewObjArrayArgs].lvExactSize())
    {
        lvaNewObjArrayArgs = lvaGrabTemp(false DEBUGARG("NewObjArrayArgs"));
        lvaSetStruct(lvaNewObjArrayArgs, typGetBlkLayout(dimensionsSize), false);
    }

    // The side-effects may include allocation of more multi-dimensional arrays. Spill all side-effects
    // to ensure that the shared lvaNewObjArrayArgs local variable is only ever used to pass arguments
    // to one allocation at a time.
    impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("impImportNewObjArray"));

    //
    // The arguments of the CORINFO_HELP_NEW_MDARR helper are:
    //  - Array class handle
    //  - Number of dimension arguments
    //  - Pointer to block of int32 dimensions: address of lvaNewObjArrayArgs temp.
    //

    node = gtNewLclVarAddrNode(lvaNewObjArrayArgs);

    // Pop dimension arguments from the stack one at a time and store it
    // into lvaNewObjArrayArgs temp.
    for (int i = pCallInfo->sig.numArgs - 1; i >= 0; i--)
    {
        GenTree* arg   = impImplicitIorI4Cast(impPopStack().val, TYP_INT);
        GenTree* store = gtNewStoreLclFldNode(lvaNewObjArrayArgs, TYP_INT, sizeof(INT32) * i, arg);
        node           = gtNewOperNode(GT_COMMA, node->TypeGet(), store, node);
    }

    CorInfoHelpFunc helper = info.compCompHnd->getArrayRank(pResolvedToken->hClass) == 1 ? CORINFO_HELP_NEW_MDARR_RARE
                                                                                         : CORINFO_HELP_NEW_MDARR;

    node = gtNewHelperCallNode(helper, TYP_REF, classHandle, gtNewIconNode(pCallInfo->sig.numArgs), node);

    node->AsCall()->compileTimeHelperArgumentHandle = (CORINFO_GENERIC_HANDLE)pResolvedToken->hClass;

    // Remember that this function contains 'new' of a MD array.
    optMethodFlags |= OMF_HAS_MDNEWARRAY;

    impPushOnStack(node, typeInfo(pResolvedToken->hClass));
}

//------------------------------------------------------------------------
// impInitClass: Build a node to initialize the class before accessing the
//               field if necessary
//
// Arguments:
//    pResolvedToken - The CORINFO_RESOLVED_TOKEN that has been initialized
//                     by a call to CEEInfo::resolveToken().
//
// Return Value: If needed, a pointer to the node that will perform the class
//               initializtion.  Otherwise, nullptr.
//

GenTree* Compiler::impInitClass(CORINFO_RESOLVED_TOKEN* pResolvedToken)
{
    CorInfoInitClassResult initClassResult =
        info.compCompHnd->initClass(pResolvedToken->hField, info.compMethodHnd, impTokenLookupContextHandle);

    if ((initClassResult & CORINFO_INITCLASS_USE_HELPER) == 0)
    {
        return nullptr;
    }
    bool runtimeLookup;

    GenTree* node = impParentClassTokenToHandle(pResolvedToken, &runtimeLookup);

    if (node == nullptr)
    {
        assert(compDonotInline());
        return nullptr;
    }

    if (runtimeLookup)
    {
        node = gtNewHelperCallNode(CORINFO_HELP_INITCLASS, HelperInitClassRetType, node);
    }
    else
    {
        // Call the shared non gc static helper, as its the fastest
        node = fgGetSharedCCtor(pResolvedToken->hClass);
    }

    return node;
}

//------------------------------------------------------------------------
// impCanReorderWithNullCheck:
//   Check if the specified tree can be reordered with a null check.
//
// Arguments:
//    tree - The tree
//
// Return Value:
//    True if it would not be observable whether a null check threw before or
//    after the specified node.
//
bool Compiler::impCanReorderWithNullCheck(GenTree* tree)
{
    if ((tree->gtFlags & (GTF_PERSISTENT_SIDE_EFFECTS | GTF_ORDER_SIDEEFF)) != 0)
    {
        return false;
    }

    if (((tree->gtFlags & GTF_EXCEPT) != 0) && (gtCollectExceptions(tree) != ExceptionSetFlags::NullReferenceException))
    {
        return false;
    }

    return true;
}

//------------------------------------------------------------------------
// impImportStaticReadOnlyField: Tries to import 'static readonly' field
//    as a constant if the host type is statically initialized.
//
// Arguments:
//    field    - 'static readonly' field
//    ownerCls - class handle of the type the given field defined in
//
// Return Value:
//    The tree representing the constant value of the statically initialized
//    readonly tree.
//
GenTree* Compiler::impImportStaticReadOnlyField(CORINFO_FIELD_HANDLE field, CORINFO_CLASS_HANDLE ownerCls)
{
    if (!opts.OptimizationEnabled())
    {
        return nullptr;
    }

    JITDUMP("\nChecking if we can import 'static readonly' as a jit-time constant... ")

    CORINFO_CLASS_HANDLE fieldClsHnd;
    var_types            fieldType = JITtype2varType(info.compCompHnd->getFieldType(field, &fieldClsHnd, ownerCls));

    const int bufferSize         = sizeof(uint64_t);
    uint8_t   buffer[bufferSize] = {0};
    if (varTypeIsIntegral(fieldType) || varTypeIsFloating(fieldType) || (fieldType == TYP_REF))
    {
        assert(bufferSize >= genTypeSize(fieldType));
        if (info.compCompHnd->getStaticFieldContent(field, buffer, genTypeSize(fieldType)))
        {
            GenTree* cnsValue = gtNewGenericCon(fieldType, buffer);
            if (cnsValue != nullptr)
            {
                JITDUMP("... success! The value is:\n");
                DISPTREE(cnsValue);
                return cnsValue;
            }
        }
    }
    else if (fieldType == TYP_STRUCT)
    {
        unsigned totalSize = info.compCompHnd->getClassSize(fieldClsHnd);
        unsigned fieldsCnt = info.compCompHnd->getClassNumInstanceFields(fieldClsHnd);

        // For large structs we only want to handle "initialized with zero" case
        // e.g. Guid.Empty and decimal.Zero static readonly fields.
        if ((totalSize > TARGET_POINTER_SIZE) || (fieldsCnt != 1))
        {
            JITDUMP("checking if we can do anything for a large struct ...");
            const int MaxStructSize = 64;
            if ((totalSize == 0) || (totalSize > MaxStructSize))
            {
                // Limit to 64 bytes for better throughput
                JITDUMP("struct is larger than 64 bytes - bail out.");
                return nullptr;
            }

            uint8_t buffer[MaxStructSize] = {0};
            if (info.compCompHnd->getStaticFieldContent(field, buffer, totalSize))
            {
#ifdef FEATURE_SIMD
                // First, let's check whether field is a SIMD vector and import it as GT_CNS_VEC
                int simdWidth = getSIMDTypeSizeInBytes(fieldClsHnd);
                if (simdWidth > 0)
                {
                    assert((totalSize <= 64) && (totalSize <= MaxStructSize));

#if defined(TARGET_ARM64)
                    // The VM returns the concrete runtime contents of the field, but a scalable GT_CNS_VEC
                    // represents a pattern rather than an arbitrary byte sequence. Leave the field as a load
                    // since the runtime contents cannot, in general, be represented as a scalable constant.
                    if (simdWidth == SIZE_UNKNOWN)
                    {
                        return nullptr;
                    }
#endif // TARGET_ARM64

                    var_types simdType = getSIMDTypeForSize(simdWidth);

                    bool hwAccelerated = true;
#ifdef TARGET_XARCH
                    if (simdType == TYP_SIMD64)
                    {
                        hwAccelerated = compOpportunisticallyDependsOn(InstructionSet_AVX512);
                    }
                    else if (simdType == TYP_SIMD32)
                    {
                        hwAccelerated = compOpportunisticallyDependsOn(InstructionSet_AVX);
                    }
                    else
#endif // TARGET_XARCH
                    {
                        // SIMD8, SIMD12, SIMD16 are covered by baseline ISA requirement
                        assert((simdType == TYP_SIMD8) || (simdType == TYP_SIMD12) || (simdType == TYP_SIMD16));
                    }

                    if (hwAccelerated)
                    {
                        GenTreeVecCon* vec = gtNewVconNode(simdType);
                        memcpy(&vec->gtSimdVal, buffer, totalSize);
                        return vec;
                    }
                }
#endif // FEATURE_SIMD

                for (unsigned i = 0; i < totalSize; i++)
                {
                    if (buffer[i] != 0)
                    {
                        // Value is not all zeroes - bail out.
                        // Although, We might eventually support that too.
                        JITDUMP("value is not all zeros - bail out.");
                        return nullptr;
                    }
                }

                JITDUMP("Success! Optimizing to STORE_LCL_VAR<struct>(0).");
                unsigned structTempNum = lvaGrabTemp(true DEBUGARG("folding static readonly field empty struct"));
                lvaSetStruct(structTempNum, fieldClsHnd, false);

                impStoreToTemp(structTempNum, gtNewIconNode(0), CHECK_SPILL_NONE);

                return gtNewLclVarNode(structTempNum);
            }

            JITDUMP("getStaticFieldContent returned false - bail out.");
            return nullptr;
        }

        // Only single-field structs are supported here to avoid potential regressions where
        // Metadata-driven struct promotion leads to regressions.

        CORINFO_FIELD_HANDLE innerField = info.compCompHnd->getFieldInClass(fieldClsHnd, 0);
        CORINFO_CLASS_HANDLE innerFieldClsHnd;
        var_types            fieldVarType =
            JITtype2varType(info.compCompHnd->getFieldType(innerField, &innerFieldClsHnd, fieldClsHnd));

        // Technically, we can support frozen gc refs here and maybe floating point in future
        if (!varTypeIsIntegral(fieldVarType))
        {
            JITDUMP("struct has non-primitive fields - bail out.");
            return nullptr;
        }

        unsigned fldOffset = info.compCompHnd->getFieldOffset(innerField);

        if ((fldOffset != 0) || (totalSize != genTypeSize(fieldVarType)) || (totalSize == 0))
        {
            // The field is expected to be of the exact size as the struct with 0 offset
            JITDUMP("struct has complex layout - bail out.");
            return nullptr;
        }

        const int bufferSize         = TARGET_POINTER_SIZE;
        uint8_t   buffer[bufferSize] = {0};

        if ((totalSize > bufferSize) || !info.compCompHnd->getStaticFieldContent(field, buffer, totalSize))
        {
            return nullptr;
        }

        unsigned structTempNum = lvaGrabTemp(true DEBUGARG("folding static readonly field struct"));
        lvaSetStruct(structTempNum, fieldClsHnd, false);

        GenTree* constValTree = gtNewGenericCon(fieldVarType, buffer);
        assert(constValTree != nullptr);

        GenTree* fieldStoreTree = gtNewStoreLclFldNode(structTempNum, fieldVarType, fldOffset, constValTree);
        impAppendTree(fieldStoreTree, CHECK_SPILL_NONE, impCurStmtDI);

        JITDUMP("Folding 'static readonly %s' field to a STORE_LCL_FLD(CNS) node\n", eeGetClassName(fieldClsHnd));

        return impCreateLocalNode(structTempNum DEBUGARG(0));
    }
    return nullptr;
}

//------------------------------------------------------------------------
// impImportStaticFieldAddress: Generate an address of a static field
//
// Arguments:
//   pResolvedToken - resolved token for the static field to access
//   access         - type of access to the field, distinguishes address vs load/store
//   pFieldInfo     - EE instructions for accessing the field
//   lclTyp         - type of the field
//   pIndirFlags    - in/out parameter for the field indirection flags (e. g. IND_INITCLASS)
//   pIsHoistable   - optional out parameter - whether any type initialization side
//                    effects of the returned tree can be hoisted to occur earlier
//
// Return Value:
//   Tree representing the field's address.
//
// Notes:
//   Ordinary static fields never overlap. RVA statics, however, can overlap (if they're
//   mapped to the same ".data" declaration). That said, such mappings only appear to be
//   possible with ILASM, and in ILASM-produced (ILONLY) images, RVA statics are always
//   read-only (using "stsfld" on them is UB). In mixed-mode assemblies, RVA statics can
//   be mutable, but the only current producer of such images, the C++/CLI compiler, does
//   not appear to support mapping different fields to the same address. So we will say
//   that "mutable overlapping RVA statics" are UB as well.
//
GenTree* Compiler::impImportStaticFieldAddress(CORINFO_RESOLVED_TOKEN* pResolvedToken,
                                               CORINFO_ACCESS_FLAGS    access,
                                               CORINFO_FIELD_INFO*     pFieldInfo,
                                               var_types               lclTyp,
                                               GenTreeFlags*           pIndirFlags,
                                               bool*                   pIsHoistable)
{
    // For statics that are not "boxed", the initial address tree will contain the field sequence.
    // For those that are, we will attach it later, when adding the indirection for the box, since
    // that tree will represent the true address.
    bool isBoxedStatic  = (pFieldInfo->fieldFlags & CORINFO_FLG_FIELD_STATIC_IN_HEAP) != 0;
    bool isSharedStatic = (pFieldInfo->fieldAccessor == CORINFO_FIELD_STATIC_GENERICS_STATIC_HELPER) ||
                          (pFieldInfo->fieldAccessor == CORINFO_FIELD_STATIC_READYTORUN_HELPER);
    FieldSeq::FieldKind fieldKind =
        isSharedStatic ? FieldSeq::FieldKind::SharedStatic : FieldSeq::FieldKind::SimpleStatic;

    bool hasConstAddr = (pFieldInfo->fieldAccessor == CORINFO_FIELD_STATIC_ADDRESS) ||
                        (pFieldInfo->fieldAccessor == CORINFO_FIELD_STATIC_RVA_ADDRESS);

    FieldSeq* innerFldSeq;
    FieldSeq* outerFldSeq;
    if (isBoxedStatic)
    {
        innerFldSeq = nullptr;
        outerFldSeq = GetFieldSeqStore()->Create(pResolvedToken->hField, TARGET_POINTER_SIZE, fieldKind);
    }
    else
    {
        ssize_t offset;
        if (hasConstAddr)
        {
            // Change SimpleStatic to SimpleStaticKnownAddress
            assert(fieldKind == FieldSeq::FieldKind::SimpleStatic);
            fieldKind = FieldSeq::FieldKind::SimpleStaticKnownAddress;

            assert(pFieldInfo->fieldLookup.accessType == IAT_VALUE);
            offset = reinterpret_cast<ssize_t>(pFieldInfo->fieldLookup.addr);
        }
        else
        {
            offset = pFieldInfo->offset;
        }

        innerFldSeq = GetFieldSeqStore()->Create(pResolvedToken->hField, offset, fieldKind);
        outerFldSeq = nullptr;
    }

    bool         isHoistable = false;
    unsigned     typeIndex   = 0;
    GenTreeFlags indirFlags  = GTF_EMPTY;
    GenTree*     op1;
    switch (pFieldInfo->fieldAccessor)
    {
        case CORINFO_FIELD_STATIC_GENERICS_STATIC_HELPER:
        {
            // We first call a special helper to get the statics base pointer
            op1 = impParentClassTokenToHandle(pResolvedToken);

            // compIsForInlining() is false so we should not get NULL here
            assert(op1 != nullptr);

            var_types type = TYP_BYREF;

            switch (pFieldInfo->helper)
            {
                case CORINFO_HELP_GET_NONGCTHREADSTATIC_BASE:
                case CORINFO_HELP_GET_GCSTATIC_BASE:
                case CORINFO_HELP_GET_NONGCSTATIC_BASE:
                case CORINFO_HELP_GET_GCTHREADSTATIC_BASE:
                    break;
                default:
                    assert(!"unknown generic statics helper");
                    break;
            }

            isHoistable = !s_helperCallProperties.MayRunCctor(pFieldInfo->helper) ||
                          (info.compCompHnd->getClassAttribs(pResolvedToken->hClass) & CORINFO_FLG_BEFOREFIELDINIT);
            op1 = gtNewHelperCallNode(pFieldInfo->helper, type, op1);
            if (isHoistable)
            {
                op1->gtFlags |= GTF_CALL_HOISTABLE;
            }
            if (IsStaticHelperEligibleForExpansion(op1))
            {
                // Mark the helper call with the initClsHnd so that rewriting it for expansion can reliably fail
                op1->AsCall()->gtInitClsHnd = pResolvedToken->hClass;
            }
            op1 = gtNewOperNode(GT_ADD, type, op1, gtNewIconNode(pFieldInfo->offset, innerFldSeq));
        }
        break;

        case CORINFO_FIELD_STATIC_TLS_MANAGED:

#ifdef FEATURE_READYTORUN
            if (!IsAot())
#endif // FEATURE_READYTORUN
            {
                if ((pFieldInfo->helper == CORINFO_HELP_GETDYNAMIC_NONGCTHREADSTATIC_BASE_NOCTOR_OPTIMIZED) ||
                    (pFieldInfo->helper == CORINFO_HELP_GETDYNAMIC_NONGCTHREADSTATIC_BASE_OPTIMIZED) ||
                    (pFieldInfo->helper == CORINFO_HELP_GETDYNAMIC_NONGCTHREADSTATIC_BASE_NOCTOR_OPTIMIZED2) ||
                    (pFieldInfo->helper == CORINFO_HELP_GETDYNAMIC_NONGCTHREADSTATIC_BASE_NOCTOR_OPTIMIZED2_NOJITOPT))
                {
                    typeIndex = info.compCompHnd->getThreadLocalFieldInfo(pResolvedToken->hField, false);
                }
                else
                {
                    assert((pFieldInfo->helper == CORINFO_HELP_GETDYNAMIC_GCTHREADSTATIC_BASE_NOCTOR_OPTIMIZED) ||
                           (pFieldInfo->helper == CORINFO_HELP_GETDYNAMIC_GCTHREADSTATIC_BASE_OPTIMIZED));
                    typeIndex = info.compCompHnd->getThreadLocalFieldInfo(pResolvedToken->hField, true);
                }
            }

            FALLTHROUGH;
        case CORINFO_FIELD_STATIC_SHARED_STATIC_HELPER:
        {
#ifdef FEATURE_READYTORUN
            if (IsAot())
            {
                GenTreeFlags callFlags = GTF_EMPTY;

                if (!s_helperCallProperties.MayRunCctor(pFieldInfo->helper) ||
                    (info.compCompHnd->getClassAttribs(pResolvedToken->hClass) & CORINFO_FLG_BEFOREFIELDINIT))
                {
                    isHoistable = true;
                    callFlags |= GTF_CALL_HOISTABLE;
                }

                if (pFieldInfo->fieldAccessor == CORINFO_FIELD_STATIC_TLS_MANAGED)
                {
                    assert(pFieldInfo->helper == CORINFO_HELP_READYTORUN_THREADSTATIC_BASE);
                    op1 = gtNewHelperCallNode(CORINFO_HELP_READYTORUN_THREADSTATIC_BASE_NOCTOR, TYP_BYREF);

                    op1->AsCall()->gtInitClsHnd = pResolvedToken->hClass;
                    op1->AsCall()->setEntryPoint(pFieldInfo->fieldLookup);
                    op1->gtFlags |= callFlags;

                    op1 = gtNewOperNode(GT_ADD, op1->TypeGet(), op1, gtNewIconNode(pFieldInfo->offset, innerFldSeq));

                    m_preferredInitCctor = CORINFO_HELP_READYTORUN_GCSTATIC_BASE;
                    break;
                }

                op1 = gtNewHelperCallNode(pFieldInfo->helper, TYP_BYREF);
                if (pResolvedToken->hClass == info.compClassHnd && m_preferredInitCctor == CORINFO_HELP_UNDEF &&
                    (pFieldInfo->helper == CORINFO_HELP_READYTORUN_GCSTATIC_BASE ||
                     pFieldInfo->helper == CORINFO_HELP_READYTORUN_NONGCSTATIC_BASE))
                {
                    m_preferredInitCctor = pFieldInfo->helper;
                }

                if (IsStaticHelperEligibleForExpansion(op1))
                {
                    // Keep class handle attached to the helper call since it's difficult to restore it.
                    op1->AsCall()->gtInitClsHnd = pResolvedToken->hClass;
                }

                op1->gtFlags |= callFlags;

                op1->AsCall()->setEntryPoint(pFieldInfo->fieldLookup);
            }
            else
#endif
            {
                op1         = fgGetStaticsCCtorHelper(pResolvedToken->hClass, pFieldInfo->helper, typeIndex);
                isHoistable = isHoistable || (op1->gtFlags & GTF_CALL_HOISTABLE);
            }

            op1 = gtNewOperNode(GT_ADD, op1->TypeGet(), op1, gtNewIconNode(pFieldInfo->offset, innerFldSeq));
            break;
        }

        case CORINFO_FIELD_STATIC_RELOCATABLE:
        {
#ifdef FEATURE_READYTORUN
            assert(fieldKind == FieldSeq::FieldKind::SimpleStatic);
            assert(innerFldSeq != nullptr);

            size_t fldAddr = (size_t)pFieldInfo->fieldLookup.addr;
            if (pFieldInfo->fieldLookup.accessType == IAT_VALUE)
            {
                op1 = gtNewIconHandleNode(fldAddr, GTF_ICON_STATIC_HDL);
            }
            else
            {
                assert(pFieldInfo->fieldLookup.accessType == IAT_PVALUE);
                op1 = gtNewIndOfIconHandleNode(TYP_I_IMPL, fldAddr, GTF_ICON_STATIC_ADDR_PTR);
            }
            GenTree* offset = gtNewIconNode(pFieldInfo->offset, innerFldSeq);
            isHoistable     = true;
            op1             = gtNewOperNode(GT_ADD, TYP_I_IMPL, op1, offset);
#else
            unreached();
#endif // FEATURE_READYTORUN
        }
        break;

        case CORINFO_FIELD_STATIC_READYTORUN_HELPER:
        {
#ifdef FEATURE_READYTORUN
            assert(IsAot());
            assert(!compIsForInlining());
            CORINFO_LOOKUP_KIND kind;
            info.compCompHnd->getLocationOfThisType(info.compMethodHnd, &kind);
            assert(kind.needsRuntimeLookup);

            GenTree* ctxTree = getRuntimeContextTree(kind.runtimeLookupKind);

            CorInfoHelpFunc helper    = CORINFO_HELP_READYTORUN_GENERIC_STATIC_BASE;
            GenTreeFlags    callFlags = GTF_EMPTY;

            if (!s_helperCallProperties.MayRunCctor(helper) ||
                (info.compCompHnd->getClassAttribs(pResolvedToken->hClass) & CORINFO_FLG_BEFOREFIELDINIT))
            {
                isHoistable = true;
                callFlags |= GTF_CALL_HOISTABLE;
            }
            var_types type = TYP_BYREF;
            op1            = gtNewHelperCallNode(helper, type, ctxTree);
            op1->gtFlags |= callFlags;

            op1->AsCall()->setEntryPoint(pFieldInfo->fieldLookup);
            op1 = gtNewOperNode(GT_ADD, type, op1, gtNewIconNode(pFieldInfo->offset, innerFldSeq));
#else
            unreached();
#endif // FEATURE_READYTORUN
        }
        break;

        default:
        {
            bool isStaticReadOnlyInitedRef = false;

#ifdef TARGET_64BIT
            // TODO-CQ: enable this optimization for 32 bit targets.
            if (!isBoxedStatic && (lclTyp == TYP_REF) && ((access & CORINFO_ACCESS_GET) != 0) &&
                ((*pIndirFlags & GTF_IND_VOLATILE) == 0))
            {
                bool isSpeculative = true;
                if ((info.compCompHnd->getStaticFieldCurrentClass(pResolvedToken->hField, &isSpeculative) !=
                     NO_CLASS_HANDLE))
                {
                    isStaticReadOnlyInitedRef = !isSpeculative;
                }
            }
#endif // TARGET_64BIT

            assert(pFieldInfo->fieldLookup.accessType == IAT_VALUE);
            size_t       fldAddr = reinterpret_cast<size_t>(pFieldInfo->fieldLookup.addr);
            GenTreeFlags handleKind;
            if (isBoxedStatic)
            {
                handleKind = GTF_ICON_STATIC_BOX_PTR;
            }
            else if (isStaticReadOnlyInitedRef)
            {
                handleKind = GTF_ICON_CONST_PTR;
            }
            else
            {
                handleKind = GTF_ICON_STATIC_HDL;
            }
            isHoistable = true;
            op1         = gtNewIconHandleNode(fldAddr, handleKind, innerFldSeq);
            INDEBUG(op1->AsIntCon()->SetTargetHandle(reinterpret_cast<size_t>(pResolvedToken->hField)));

            if (pFieldInfo->fieldFlags & CORINFO_FLG_FIELD_INITCLASS)
            {
                indirFlags |= GTF_IND_INITCLASS;
            }
            if (isStaticReadOnlyInitedRef)
            {
                indirFlags |= (GTF_IND_INVARIANT | GTF_IND_NONNULL);
            }
            break;
        }
    }

    if (isBoxedStatic)
    {
        op1 = gtNewIndir(TYP_REF, op1, GTF_IND_NONFAULTING | GTF_IND_INVARIANT | GTF_IND_NONNULL | indirFlags);
        op1 = gtNewOperNode(GT_ADD, TYP_BYREF, op1, gtNewIconNode(TARGET_POINTER_SIZE, outerFldSeq));

        indirFlags &= ~GTF_IND_INITCLASS;
    }

    *pIndirFlags |= indirFlags;

    if (pIsHoistable != nullptr)
    {
        *pIsHoistable = isHoistable;
    }

    return op1;
}

//------------------------------------------------------------------------
// impAnnotateFieldIndir: Set some flags on a field indirection.
//
// Arguments:
//    indir - The field indirection node
//
// Notes:
//    Exists to preserve previous behavior. New code should not call this.
//
void Compiler::impAnnotateFieldIndir(GenTreeIndir* indir)
{
    if (indir->Addr()->OperIs(GT_FIELD_ADDR))
    {
        GenTreeFieldAddr* addr = indir->Addr()->AsFieldAddr();

        if (!indir->IsVolatile() && addr->IsInstance() && addr->GetFldObj()->OperIs(GT_LCL_ADDR))
        {
            indir->gtFlags &= ~GTF_GLOB_REF;
            if (indir->OperIsStore())
            {
                indir->gtFlags |= indir->Data()->gtFlags & GTF_GLOB_REF;
            }
        }
        else
        {
            assert((indir->gtFlags & GTF_GLOB_REF) != 0);
        }

        addr->gtFlags |= GTF_FLD_DEREFERENCED;
    }
}

// In general try to call this before most of the verification work.  Most people expect the access
// exceptions before the verification exceptions.  If you do this after, that usually doesn't happen.  Turns
// out if you can't access something we also think that you're unverifiable for other reasons.
void Compiler::impHandleAccessAllowed(CorInfoIsAccessAllowedResult result, CORINFO_HELPER_DESC* helperCall)
{
    if (result != CORINFO_ACCESS_ALLOWED)
    {
        impHandleAccessAllowedInternal(result, helperCall);
    }
}

void Compiler::impHandleAccessAllowedInternal(CorInfoIsAccessAllowedResult result, CORINFO_HELPER_DESC* helperCall)
{
    switch (result)
    {
        case CORINFO_ACCESS_ALLOWED:
            break;
        case CORINFO_ACCESS_ILLEGAL:
            impInsertHelperCall(helperCall);
            break;
    }
}

void Compiler::impInsertHelperCall(CORINFO_HELPER_DESC* helperInfo)
{
    assert(helperInfo->helperNum != CORINFO_HELP_UNDEF);

    /* TODO-Review:
     * Mark as CSE'able, and hoistable.  Consider marking hoistable unless you're in the inlinee.
     * Also, consider sticking this in the first basic block.
     */
    GenTreeCall* callout = gtNewHelperCallNode(helperInfo->helperNum, TYP_VOID);
    // Add the arguments
    for (unsigned i = helperInfo->numArgs; i > 0; --i)
    {
        const CORINFO_HELPER_ARG& helperArg  = helperInfo->args[i - 1];
        GenTree*                  currentArg = nullptr;
        switch (helperArg.argType)
        {
            case CORINFO_HELPER_ARG_TYPE_Field:
                currentArg = gtNewIconEmbFldHndNode(helperArg.fieldHandle);
                break;
            case CORINFO_HELPER_ARG_TYPE_Method:
                currentArg = gtNewIconEmbMethHndNode(helperArg.methodHandle);
                break;
            case CORINFO_HELPER_ARG_TYPE_Class:
                currentArg = gtNewIconEmbClsHndNode(helperArg.classHandle);
                break;
            case CORINFO_HELPER_ARG_TYPE_Module:
                currentArg = gtNewIconEmbScpHndNode(helperArg.moduleHandle);
                break;
            case CORINFO_HELPER_ARG_TYPE_Const:
                currentArg = gtNewIconNode(helperArg.constant);
                break;
            default:
                NO_WAY("Illegal helper arg type");
        }
        callout->gtArgs.PushFront(this, NewCallArg::Primitive(currentArg));
    }

    impAppendTree(callout, CHECK_SPILL_NONE, impCurStmtDI);
}

/********************************************************************************
 *
 * Returns true if the current opcode and and the opcodes following it correspond
 * to a supported tail call IL pattern.
 *
 */
bool Compiler::impIsTailCallILPattern(
    bool tailPrefixed, OPCODE curOpcode, const BYTE* codeAddrOfNextOpcode, const BYTE* codeEnd, bool isRecursive)
{
    // Bail out if the current opcode is not a call.
    if (!impOpcodeIsCallOpcode(curOpcode))
    {
        return false;
    }

#if !FEATURE_TAILCALL_OPT_SHARED_RETURN
    // If shared ret tail opt is not enabled, we will enable
    // it for recursive methods.
    if (isRecursive)
#endif
    {
        // we can actually handle if the ret is in a fallthrough block, as long as that is the only part of the
        // sequence. Make sure we don't go past the end of the IL however.
        codeEnd = min(codeEnd + 1, info.compCode + info.compILCodeSize);
    }

    // Bail out if there is no next opcode after call
    if (codeAddrOfNextOpcode >= codeEnd)
    {
        return false;
    }

    OPCODE nextOpcode = (OPCODE)getU1LittleEndian(codeAddrOfNextOpcode);

    return (nextOpcode == CEE_RET);
}

/*****************************************************************************
 *
 * Determine whether the call could be converted to an implicit tail call
 *
 */
bool Compiler::impIsImplicitTailCallCandidate(
    OPCODE opcode, const BYTE* codeAddrOfNextOpcode, const BYTE* codeEnd, int prefixFlags, bool isRecursive)
{

#if FEATURE_TAILCALL_OPT
    if (!opts.compTailCallOpt)
    {
        return false;
    }

    if (opts.OptimizationDisabled())
    {
        return false;
    }

    // must not be tail prefixed
    if (prefixFlags & PREFIX_TAILCALL_EXPLICIT)
    {
        return false;
    }

#if !FEATURE_TAILCALL_OPT_SHARED_RETURN
    // the block containing call is marked as BBJ_RETURN
    // We allow shared ret tail call optimization on recursive calls even under
    // !FEATURE_TAILCALL_OPT_SHARED_RETURN.
    if (!isRecursive && !compCurBB->KindIs(BBJ_RETURN))
        return false;
#endif // !FEATURE_TAILCALL_OPT_SHARED_RETURN

    // must be call+ret or call+pop+ret
    if (!impIsTailCallILPattern(false, opcode, codeAddrOfNextOpcode, codeEnd, isRecursive) &&
        ((prefixFlags & PREFIX_IS_ASYNC_VERSION_TAIL_AWAIT) == 0))
    {
        return false;
    }

    return true;
#else
    return false;
#endif // FEATURE_TAILCALL_OPT
}

/*****************************************************************************
   For struct return values, re-type the operand in the case where the ABI
   does not use a struct return buffer
 */

//------------------------------------------------------------------------
// impFixupStructReturnType: Adjust a struct value being returned.
//
// In the multi-reg case, we force IR to be one of the following:
// GT_RETURN(LCL_VAR) or GT_RETURN(CALL). If op is anything other than
// a lclvar or call, it is assigned to a temp, which is then returned.
// In the non-multireg case, calls that return via a return buffer are
// materialized into an address-taken temp. Such a call can reach here when
// an intrinsic such as "Unsafe.BitCast" forwards it as the return value of
// a method whose own return type does not use a return buffer; it may be a
// GT_CALL or the GT_RET_EXPR placeholder of an inline candidate.
//
// Arguments:
//    op - the return value
//
// Return Value:
//    The (possibly modified) value to return.
//
GenTree* Compiler::impFixupStructReturnType(GenTree* op)
{
    assert(varTypeIsStruct(info.compRetType));
    assert(info.compRetBuffArg == BAD_VAR_NUM);

    JITDUMP("\nimpFixupStructReturnType: retyping\n");
    DISPTREE(op);

    GenTreeCall* retBufCall = nullptr;

    if (op->IsCall())
    {
        retBufCall = op->AsCall();
    }
    else if (op->OperIs(GT_RET_EXPR))
    {
        // The placeholder was created during this importation, so it cannot have been
        // substituted yet; only "gtSubstExpr" can form chains of GT_RET_EXPRs, and those
        // are walked later by "UpdateInlineReturnExpressionPlaceHolder".
        assert(op->AsRetExpr()->gtSubstExpr == nullptr);
        retBufCall = op->AsRetExpr()->gtInlineCandidate;
    }

    if ((retBufCall != nullptr) && retBufCall->ShouldHaveRetBufArg())
    {
        unsigned tmpNum = lvaGrabTemp(true DEBUGARG("pseudo return buffer"));

        // No need to spill anything as we're about to return.
        impStoreToTemp(tmpNum, op, CHECK_SPILL_NONE);

        op = gtNewLclvNode(tmpNum, info.compRetType);
        JITDUMP("\nimpFixupStructReturnType: created a pseudo-return buffer\n");
        DISPTREE(op);

        // The temp may still need to be marked as a multi-reg return below.
    }

    if (compMethodReturnsMultiRegRetType() || op->IsMultiRegNode())
    {
        // We can use any local with multiple registers (it will be forced to memory on mismatch),
        // except for implicit byrefs (they may turn into indirections).
        if (op->OperIs(GT_LCL_VAR) && !lvaIsImplicitByRefLocal(op->AsLclVar()->GetLclNum()))
        {
            // Note that this is a multi-reg return.
            unsigned lclNum                  = op->AsLclVarCommon()->GetLclNum();
            lvaTable[lclNum].lvIsMultiRegRet = true;

            // TODO-1stClassStructs: Handle constant propagation and CSE-ing of multireg returns.
            op->gtFlags |= GTF_DONT_CSE;

            return op;
        }

        // In contrast, we can only use multi-reg calls directly if they have the exact same ABI.
        // Calling convention equality is a conservative approximation for that check.
        if (op->IsCall() &&
            (op->AsCall()->GetUnmanagedCallConv() == info.compCallConv)
#if defined(TARGET_ARMARCH) || defined(TARGET_LOONGARCH64) || defined(TARGET_RISCV64)
            // TODO-Review: this seems unnecessary. Return ABI doesn't change under varargs.
            && !op->AsCall()->IsVarargs()
#endif // defined(TARGET_ARMARCH) || defined(TARGET_LOONGARCH64) || defined(TARGET_RISCV64)
        )
        {
            return op;
        }

        if (op->IsCall())
        {
            // We cannot tail call because control needs to return to fixup the calling convention
            // for result return.
            op->AsCall()->gtCallMoreFlags &= ~GTF_CALL_M_TAILCALL;
            op->AsCall()->gtCallMoreFlags &= ~GTF_CALL_M_EXPLICIT_TAILCALL;
        }

        // The backend does not support other struct-producing nodes (e. g. OBJs) as sources of multi-reg returns.
        // It also does not support assembling a multi-reg node into one register (for RETURN nodes at least).
        return impStoreMultiRegValueToVar(op, info.compMethodInfo->args.retTypeClass DEBUGARG(info.compCallConv));
    }

    // Not a multi-reg return or value, we can simply use it directly.
    return op;
}

//------------------------------------------------------------------------
// impImportLeave: canonicalize flow when leaving a protected region
//
// Arguments:
//   block - block with BBJ_LEAVE jump kind to canonicalize
//
// Notes:
//
//   CEE_LEAVE may be jumping out of a protected block, viz, a catch or a
//   finally-protected try. We find the finally blocks protecting the current
//   offset (in order) by walking over the complete exception table and
//   finding enclosing clauses. This assumes that the table is sorted.
//   This will create a series of BBJ_CALLFINALLY/BBJ_CALLFINALLYRET ->
//   BBJ_CALLFINALLY/BBJ_CALLFINALLYRET ... -> BBJ_ALWAYS.
//
//   If we are leaving a catch handler, we need to attach the
//   ENDCATCHes to the correct BBJ_CALLFINALLY blocks.
//
//   After this function, the BBJ_LEAVE block has been converted to a different type.
//

void Compiler::impImportLeave(BasicBlock* block)
{
#ifdef DEBUG
    if (verbose)
    {
        printf("\nBefore import CEE_LEAVE in " FMT_BB " (targeting " FMT_BB "):\n", block->bbNum,
               block->GetTarget()->bbNum);
        fgDispBasicBlocks();
        fgDispHandlerTab();
    }
#endif // DEBUG

    unsigned    blkAddr     = block->bbCodeOffs;
    BasicBlock* leaveTarget = block->GetTarget();
    unsigned    jmpAddr     = leaveTarget->bbCodeOffs;

    // LEAVE clears the stack, spill side effects, and set stack to 0

    impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("impImportLeave"));
    stackState.esStackDepth = 0;

    assert(block->KindIs(BBJ_LEAVE));
    assert(fgBBs == (BasicBlock**)0xCDCD || fgLookupBB(jmpAddr) != nullptr); // should be a BB boundary

    BasicBlock* step = nullptr;

    enum StepType
    {
        // No step type; step == NULL.
        ST_None,

        // The step block is the BBJ_CALLFINALLYRET block of a BBJ_CALLFINALLY/BBJ_CALLFINALLYRET pair.
        // That is, is step->GetFinallyContinuation() is where a finally will return to.
        ST_FinallyReturn,

        // The step block is a catch return.
        ST_Catch,

        // The step block is in a "try", created as the target for a finally return or the target for a catch return.
        ST_Try
    };
    StepType stepType = ST_None;

    unsigned  XTnum;
    EHblkDsc* HBtab;

    for (XTnum = 0, HBtab = compHndBBtab; XTnum < compHndBBtabCount; XTnum++, HBtab++)
    {
        // Grab the handler offsets

        IL_OFFSET tryBeg = HBtab->ebdTryBegOffs();
        IL_OFFSET tryEnd = HBtab->ebdTryEndOffs();
        IL_OFFSET hndBeg = HBtab->ebdHndBegOffs();
        IL_OFFSET hndEnd = HBtab->ebdHndEndOffs();

        // Is this a catch-handler we are CEE_LEAVE'ing out of?

        if (jitIsBetween(blkAddr, hndBeg, hndEnd) && !jitIsBetween(jmpAddr, hndBeg, hndEnd))
        {
            // Can't CEE_LEAVE out of a finally/fault handler
            if (HBtab->HasFinallyOrFaultHandler())
            {
                BADCODE("leave out of fault/finally block");
            }

            // We are jumping out of a catch.

            if (step == nullptr)
            {
                step = block;
                step->SetKind(BBJ_EHCATCHRET); // convert the BBJ_LEAVE to BBJ_EHCATCHRET
                stepType = ST_Catch;

#ifdef DEBUG
                if (verbose)
                {
                    printf("impImportLeave - jumping out of a catch (EH#%u), convert block " FMT_BB
                           " to BBJ_EHCATCHRET block\n",
                           XTnum, step->bbNum);
                }
#endif
            }
            else
            {
                // Create a new catch exit block in the catch region for the existing step block to jump to in this
                // scope.
                // Note: we don't know the jump target yet
                BasicBlock* exitBlock = fgNewBBinRegion(BBJ_EHCATCHRET, 0, XTnum + 1, step);

                assert(step->KindIs(BBJ_ALWAYS, BBJ_CALLFINALLYRET, BBJ_EHCATCHRET));
                assert((step == block) || !step->HasInitializedTarget());
                if (step == block)
                {
                    fgRedirectEdge(step->TargetEdgeRef(), exitBlock);
                }
                else
                {
                    FlowEdge* const newEdge = fgAddRefPred(exitBlock, step);
                    step->SetTargetEdge(newEdge); // the previous step (maybe a call to a nested finally, or a nested
                                                  // catch
                                                  // exit) returns to this block
                }

                // The new block will inherit this block's weight.
                exitBlock->inheritWeight(block);
                exitBlock->SetFlags(BBF_IMPORTED);

                // This exit block is the new step.
                step     = exitBlock;
                stepType = ST_Catch;

#ifdef DEBUG
                if (verbose)
                {
                    printf("impImportLeave - jumping out of a catch (EH#%u), new BBJ_EHCATCHRET block " FMT_BB "\n",
                           XTnum, exitBlock->bbNum);
                }
#endif
            }
        }
        else if (HBtab->HasFinallyHandler() && jitIsBetween(blkAddr, tryBeg, tryEnd) &&
                 !jitIsBetween(jmpAddr, tryBeg, tryEnd))
        {
            // We are jumping out of a finally-protected try.

            BasicBlock* callBlock;

            if (step == nullptr)
            {
                // Put the call to the finally in the enclosing region.
                unsigned callFinallyTryIndex =
                    (HBtab->ebdEnclosingTryIndex == EHblkDsc::NO_ENCLOSING_INDEX) ? 0 : HBtab->ebdEnclosingTryIndex + 1;
                unsigned callFinallyHndIndex =
                    (HBtab->ebdEnclosingHndIndex == EHblkDsc::NO_ENCLOSING_INDEX) ? 0 : HBtab->ebdEnclosingHndIndex + 1;
                callBlock = fgNewBBinRegion(BBJ_CALLFINALLY, callFinallyTryIndex, callFinallyHndIndex, block);

                // Convert the BBJ_LEAVE to BBJ_ALWAYS, jumping to the new BBJ_CALLFINALLY. This is because
                // the new BBJ_CALLFINALLY is in a different EH region, thus it can't just replace the BBJ_LEAVE,
                // which might be in the middle of the "try". In most cases, the BBJ_ALWAYS will jump to the
                // next block, and flow optimizations will remove it.
                fgRedirectEdge(block->TargetEdgeRef(), callBlock);
                block->SetKind(BBJ_ALWAYS);

                // The new block will inherit this block's weight.
                callBlock->inheritWeight(block);
                callBlock->SetFlags(BBF_IMPORTED);

                // callBlock calls the finally handler
                FlowEdge* const newEdge = fgAddRefPred(HBtab->ebdHndBeg, callBlock);
                callBlock->SetKindAndTargetEdge(BBJ_CALLFINALLY, newEdge);

#ifdef DEBUG
                if (verbose)
                {
                    printf("impImportLeave - jumping out of a finally-protected try (EH#%u), convert block " FMT_BB
                           " to BBJ_ALWAYS, add BBJ_CALLFINALLY block " FMT_BB "\n",
                           XTnum, block->bbNum, callBlock->bbNum);
                }
#endif
            }
            else
            {
                // Calling the finally block. We already have a step block that is either the call-to-finally from a
                // more nested try/finally (thus we are jumping out of multiple nested 'try' blocks, each protected by
                // a 'finally'), or the step block is the return from a catch.
                //
                // Due to ThreadAbortException, we can't have the catch return target the call-to-finally block
                // directly. Note that if a 'catch' ends without resetting the ThreadAbortException, the VM will
                // automatically re-raise the exception, using the return address of the catch (that is, the target
                // block of the BBJ_EHCATCHRET) as the re-raise address. If this address is in a finally, the VM will
                // refuse to do the re-raise, and the ThreadAbortException will get eaten (and lost). On AMD64/ARM64,
                // we put the call-to-finally thunk in a special "cloned finally" EH region that does look like a
                // finally clause to the VM. Thus, on these platforms, we can't have BBJ_EHCATCHRET target a
                // BBJ_CALLFINALLY directly. (Note that on ARM32, we don't mark the thunk specially -- it lives directly
                // within the 'try' region protected by the finally, since we generate code in such a way that execution
                // never returns to the call-to-finally call, and the finally-protected 'try' region doesn't appear on
                // stack walks.)

                assert(step->KindIs(BBJ_ALWAYS, BBJ_CALLFINALLYRET, BBJ_EHCATCHRET));
                assert((step == block) || !step->HasInitializedTarget());

                if (step->KindIs(BBJ_EHCATCHRET))
                {
                    // Need to create another step block in the 'try' region that will actually branch to the
                    // call-to-finally thunk.
                    // Note: we don't know the jump target yet
                    BasicBlock* step2 = fgNewBBinRegion(BBJ_ALWAYS, XTnum + 1, 0, step);
                    if (step == block)
                    {
                        fgRedirectEdge(step->TargetEdgeRef(), step2);
                    }
                    else
                    {
                        FlowEdge* const newEdge = fgAddRefPred(step2, step);
                        step->SetTargetEdge(newEdge);
                    }

                    step2->inheritWeight(block);
                    step2->SetFlags(BBF_IMPORTED);

#ifdef DEBUG
                    if (verbose)
                    {
                        printf("impImportLeave - jumping out of a finally-protected try (EH#%u), step block is "
                               "BBJ_EHCATCHRET (" FMT_BB "), new BBJ_ALWAYS step-step block " FMT_BB "\n",
                               XTnum, step->bbNum, step2->bbNum);
                    }
#endif

                    step = step2;
                    assert(stepType == ST_Catch); // Leave it as catch type for now.
                }

                unsigned callFinallyTryIndex;
                unsigned callFinallyHndIndex;

                callFinallyTryIndex =
                    (HBtab->ebdEnclosingTryIndex == EHblkDsc::NO_ENCLOSING_INDEX) ? 0 : HBtab->ebdEnclosingTryIndex + 1;
                callFinallyHndIndex =
                    (HBtab->ebdEnclosingHndIndex == EHblkDsc::NO_ENCLOSING_INDEX) ? 0 : HBtab->ebdEnclosingHndIndex + 1;

                assert(step->KindIs(BBJ_ALWAYS, BBJ_CALLFINALLYRET, BBJ_EHCATCHRET));
                assert((step == block) || !step->HasInitializedTarget());

                // callBlock will call the finally handler
                callBlock = fgNewBBinRegion(BBJ_CALLFINALLY, callFinallyTryIndex, callFinallyHndIndex, step);
                if (step == block)
                {
                    fgRedirectEdge(step->TargetEdgeRef(), callBlock);
                }
                else
                {
                    FlowEdge* const newEdge = fgAddRefPred(callBlock, step);
                    step->SetTargetEdge(newEdge); // the previous call to a finally returns to this call (to the next
                                                  // finally in the chain)
                }

                // The new block will inherit this block's weight.
                callBlock->inheritWeight(block);
                callBlock->SetFlags(BBF_IMPORTED);

                // callBlock calls the finally handler
                FlowEdge* const newEdge = fgAddRefPred(HBtab->ebdHndBeg, callBlock);
                callBlock->SetKindAndTargetEdge(BBJ_CALLFINALLY, newEdge);

#ifdef DEBUG
                if (verbose)
                {
                    printf("impImportLeave - jumping out of a finally-protected try (EH#%u), new BBJ_CALLFINALLY "
                           "block " FMT_BB "\n",
                           XTnum, callBlock->bbNum);
                }
#endif
            }

            // callBlock should be set up at this point
            assert(callBlock->TargetIs(HBtab->ebdHndBeg));

            // Note: we don't know the jump target yet
            step     = fgNewBBafter(BBJ_CALLFINALLYRET, callBlock, true);
            stepType = ST_FinallyReturn;

            // The new block will inherit this block's weight.
            step->inheritWeight(block);
            step->SetFlags(BBF_IMPORTED);

#ifdef DEBUG
            if (verbose)
            {
                printf("impImportLeave - jumping out of a finally-protected try (EH#%u), created step "
                       "(BBJ_CALLFINALLYRET) "
                       "block " FMT_BB "\n",
                       XTnum, step->bbNum);
            }
#endif
        }
        else if (HBtab->HasCatchHandler() && jitIsBetween(blkAddr, tryBeg, tryEnd) &&
                 !jitIsBetween(jmpAddr, tryBeg, tryEnd))
        {
            // We are jumping out of a catch-protected try.
            //
            // If we are returning from a call to a finally, then we must have a step block within a try
            // that is protected by a catch. This is so when unwinding from that finally (e.g., if code within the
            // finally raises an exception), the VM will find this step block, notice that it is in a protected region,
            // and invoke the appropriate catch.
            //
            // We also need to handle a special case with the handling of ThreadAbortException. If a try/catch
            // catches a ThreadAbortException (which might be because it catches a parent, e.g. System.Exception),
            // and the catch doesn't call System.Threading.Thread::ResetAbort(), then when the catch returns to the VM,
            // the VM will automatically re-raise the ThreadAbortException. When it does this, it uses the target
            // address of the catch return as the new exception address. That is, the re-raised exception appears to
            // occur at the catch return address. If this exception return address skips an enclosing try/catch that
            // catches ThreadAbortException, then the enclosing try/catch will not catch the exception, as it should.
            // For example:
            //
            // try {
            //    try {
            //       // something here raises ThreadAbortException
            //       LEAVE LABEL_1; // no need to stop at LABEL_2
            //    } catch (Exception) {
            //       // This catches ThreadAbortException, but doesn't call System.Threading.Thread::ResetAbort(), so
            //       // ThreadAbortException is re-raised by the VM at the address specified by the LEAVE opcode.
            //       // This is bad, since it means the outer try/catch won't get a chance to catch the re-raised
            //       // ThreadAbortException. So, instead, create step block LABEL_2 and LEAVE to that. We only
            //       // need to do this transformation if the current EH block is a try/catch that catches
            //       // ThreadAbortException (or one of its parents), however we might not be able to find that
            //       // information, so currently we do it for all catch types.
            //       LEAVE LABEL_1; // Convert this to LEAVE LABEL2;
            //    }
            //    LABEL_2: LEAVE LABEL_1; // inserted by this step creation code
            // } catch (ThreadAbortException) {
            // }
            // LABEL_1:
            //
            // Note that this pattern isn't theoretical: it occurs in ASP.NET, in IL code generated by the Roslyn C#
            // compiler.

            if ((stepType == ST_FinallyReturn) || (stepType == ST_Catch))
            {
                assert(step);
                assert((step == block) || !step->HasInitializedTarget());

                if (stepType == ST_FinallyReturn)
                {
                    assert(step->KindIs(BBJ_CALLFINALLYRET));
                }
                else
                {
                    assert(stepType == ST_Catch);
                    assert(step->KindIs(BBJ_EHCATCHRET));
                }

                // Create a new exit block in the try region for the existing step block to jump to in this scope.
                // Note: we don't know the jump target yet
                BasicBlock* catchStep = fgNewBBinRegion(BBJ_ALWAYS, XTnum + 1, 0, step);

                if (step == block)
                {
                    fgRedirectEdge(step->TargetEdgeRef(), catchStep);
                }
                else
                {
                    FlowEdge* const newEdge = fgAddRefPred(catchStep, step);
                    step->SetTargetEdge(newEdge);
                }

                // The new block will inherit this block's weight.
                catchStep->inheritWeight(block);
                catchStep->SetFlags(BBF_IMPORTED);

#ifdef DEBUG
                if (verbose)
                {
                    if (stepType == ST_FinallyReturn)
                    {
                        printf("impImportLeave - return from finally jumping out of a catch-protected try (EH#%u), new "
                               "BBJ_ALWAYS block " FMT_BB "\n",
                               XTnum, catchStep->bbNum);
                    }
                    else
                    {
                        assert(stepType == ST_Catch);
                        printf("impImportLeave - return from catch jumping out of a catch-protected try (EH#%u), new "
                               "BBJ_ALWAYS block " FMT_BB "\n",
                               XTnum, catchStep->bbNum);
                    }
                }
#endif // DEBUG

                // This block is the new step.
                step     = catchStep;
                stepType = ST_Try;
            }
        }
    }

    if (step == nullptr)
    {
        block->SetKind(BBJ_ALWAYS); // convert the BBJ_LEAVE to a BBJ_ALWAYS

#ifdef DEBUG
        if (verbose)
        {
            printf("impImportLeave - no enclosing finally-protected try blocks or catch handlers; convert CEE_LEAVE "
                   "block " FMT_BB " to BBJ_ALWAYS\n",
                   block->bbNum);
        }
#endif
    }
    else
    {
        assert((step == block) || !step->HasInitializedTarget());

        // leaveTarget is the ultimate destination of the LEAVE
        if (step == block)
        {
            fgRedirectEdge(step->TargetEdgeRef(), leaveTarget);
        }
        else
        {
            FlowEdge* const newEdge = fgAddRefPred(leaveTarget, step);
            step->SetTargetEdge(newEdge);
        }

#ifdef DEBUG
        if (verbose)
        {
            printf("impImportLeave - final destination of step blocks set to " FMT_BB "\n", leaveTarget->bbNum);
        }
#endif

        // Queue up the jump target for importing

        impImportBlockPending(leaveTarget);
    }

#ifdef DEBUG
    fgVerifyHandlerTab();

    if (verbose)
    {
        printf("\nAfter import CEE_LEAVE:\n");
        fgDispBasicBlocks();
        fgDispHandlerTab();
    }
#endif // DEBUG
}

/*****************************************************************************/
// This is called when reimporting a leave block. It resets the JumpKind,
// JumpDest, and bbNext to the original values

void Compiler::impResetLeaveBlock(BasicBlock* block, unsigned jmpAddr)
{
    // With EH Funclets, while importing leave opcode we create another block ending with BBJ_ALWAYS (call it B1)
    // and the block containing leave (say B0) is marked as BBJ_CALLFINALLY.   Say for some reason we reimport B0,
    // it is reset (in this routine) by marking as ending with BBJ_LEAVE and further down when B0 is reimported, we
    // create another BBJ_ALWAYS (call it B2). In this process B1 gets orphaned and any blocks to which B1 is the
    // only predecessor are also considered orphans and attempted to be deleted.
    //
    //  try  {
    //     ....
    //     try
    //     {
    //         ....
    //         leave OUTSIDE;  // B0 is the block containing this leave, following this would be B1
    //     } finally { }
    //  } finally { }
    //  OUTSIDE:
    //
    // In the above nested try-finally example, we create a step block (call it Bstep) which in branches to a block
    // where a finally would branch to (and such block is marked as finally target).  Block B1 branches to step block.
    // Because of re-import of B0, Bstep is also orphaned. Since Bstep is a finally target it cannot be removed.  To
    // work around this we will duplicate B0 (call it B0Dup) before resetting. B0Dup is marked as BBJ_CALLFINALLY and
    // only serves to pair up with B1 (BBJ_ALWAYS) that got orphaned. Now during orphan block deletion B0Dup and B1
    // will be treated as pair and handled correctly.
    if (block->KindIs(BBJ_CALLFINALLY))
    {
        BasicBlock* dupBlock = BasicBlock::New(this);
        dupBlock->CopyFlags(block);
        FlowEdge* const newEdge = fgAddRefPred(block->GetTarget(), dupBlock);
        dupBlock->SetKindAndTargetEdge(BBJ_CALLFINALLY, newEdge);
        dupBlock->copyEHRegion(block);
        dupBlock->SetCatchType(block->GetCatchType());

        // Mark this block as
        //  a) not referenced by any other block to make sure that it gets deleted
        //  b) weight zero
        //  c) prevent from being imported
        //  d) as internal
        dupBlock->bbRefs = 0;
        dupBlock->bbSetRunRarely();
        dupBlock->SetFlags(BBF_IMPORTED | BBF_INTERNAL);

        // Insert the block right after the block which is getting reset so that BBJ_CALLFINALLY and BBJ_ALWAYS
        // will be next to each other.
        fgInsertBBafter(block, dupBlock);

#ifdef DEBUG
        if (verbose)
        {
            printf("New Basic Block " FMT_BB " duplicate of " FMT_BB " created.\n", dupBlock->bbNum, block->bbNum);
        }
#endif
    }

    fgInitBBLookup();

    fgRedirectEdge(block->TargetEdgeRef(), fgLookupBB(jmpAddr));
    block->SetKind(BBJ_LEAVE);

    // We will leave the BBJ_ALWAYS block we introduced. When it's reimported
    // the BBJ_ALWAYS block will be unreachable, and will be removed after. The
    // reason we don't want to remove the block at this point is that if we call
    // fgInitBBLookup() again we will do it wrong as the BBJ_ALWAYS block won't be
    // added and the linked list length will be different than fgBBcount.
    //
    // Because of this incomplete cleanup. profile data may be left inconsistent.
    //
    if (block->hasProfileWeight())
    {
        // We are unlikely to be able to repair the profile.
        // For now we don't even try.
        //
        JITDUMP("\nimpResetLeaveBlock: Profile data could not be locally repaired. Data %s inconsistent.\n",
                fgPgoConsistent ? "is now" : "was already");

        if (fgPgoConsistent)
        {
            Metrics.ProfileInconsistentResetLeave++;
            fgPgoConsistent = false;
        }
    }
}

/*****************************************************************************/
// Get the first non-prefix opcode. Used for verification of valid combinations
// of prefixes and actual opcodes.

OPCODE Compiler::impGetNonPrefixOpcode(const BYTE* codeAddr, const BYTE* codeEndp)
{
    while (codeAddr < codeEndp)
    {
        OPCODE opcode = (OPCODE)getU1LittleEndian(codeAddr);
        codeAddr += sizeof(int8_t);

        if (opcode == CEE_PREFIX1)
        {
            if (codeAddr >= codeEndp)
            {
                break;
            }
            opcode = (OPCODE)(getU1LittleEndian(codeAddr) + 256);
            codeAddr += sizeof(int8_t);
        }

        switch (opcode)
        {
            case CEE_UNALIGNED:
            case CEE_VOLATILE:
            case CEE_TAILCALL:
            case CEE_CONSTRAINED:
            case CEE_READONLY:
                break;
            default:
                return opcode;
        }

        codeAddr += opcodeSizes[opcode];
    }

    return CEE_ILLEGAL;
}

GenTreeFlags Compiler::impPrefixFlagsToIndirFlags(unsigned prefixFlags)
{
    GenTreeFlags indirFlags = GTF_EMPTY;
    if ((prefixFlags & PREFIX_VOLATILE) != 0)
    {
        indirFlags |= GTF_IND_VOLATILE;
    }
    if ((prefixFlags & PREFIX_UNALIGNED) != 0)
    {
        indirFlags |= GTF_IND_UNALIGNED;
    }

    return indirFlags;
}

/*****************************************************************************/
// Checks whether the opcode is a valid opcode for volatile. and unaligned. prefixes

void Compiler::impValidateMemoryAccessOpcode(const BYTE* codeAddr, const BYTE* codeEndp, bool volatilePrefix)
{
    OPCODE opcode = impGetNonPrefixOpcode(codeAddr, codeEndp);

    if (!(
            // Opcode of all ldind and stdind happen to be in continuous, except stind.i.
            ((CEE_LDIND_I1 <= opcode) && (opcode <= CEE_STIND_R8)) || (opcode == CEE_STIND_I) ||
            (opcode == CEE_LDFLD) || (opcode == CEE_STFLD) || (opcode == CEE_LDOBJ) || (opcode == CEE_STOBJ) ||
            (opcode == CEE_INITBLK) || (opcode == CEE_CPBLK) ||
            // volatile. prefix is allowed with the ldsfld and stsfld
            (volatilePrefix && ((opcode == CEE_LDSFLD) || (opcode == CEE_STSFLD)))))
    {
        BADCODE("Invalid opcode for unaligned. or volatile. prefix");
    }
}

/*****************************************************************************
 *  Determine the result type of an arithmetic operation
 *  On 64-bit inserts upcasts when native int is mixed with int32
 *  Also inserts upcasts to double when float and double are mixed.
 */
var_types Compiler::impGetByRefResultType(genTreeOps oper, bool fUnsigned, GenTree** pOp1, GenTree** pOp2)
{
    var_types type = TYP_UNDEF;
    GenTree*  op1  = *pOp1;
    GenTree*  op2  = *pOp2;

    assert(op1 != nullptr);
    assert(op2 != nullptr);

    // Arithmetic operations are generally only allowed with primitive types, but certain operations are allowed
    // with byrefs.
    //
    if ((oper == GT_SUB) && (op1->TypeIs(TYP_BYREF) || op2->TypeIs(TYP_BYREF)))
    {
        if (op1->TypeIs(TYP_BYREF) && op2->TypeIs(TYP_BYREF))
        {
            // byref1-byref2 => gives a native int
            type = TYP_I_IMPL;
        }
        else if (genActualTypeIsIntOrI(op1) && op2->TypeIs(TYP_BYREF))
        {
            // [native] int - byref => gives a native int

            //
            // The reason is that it is possible, in managed C++,
            // to have a tree like this:
            //
            //              -
            //             / \.
            //            /   \.
            //           /     \.
            //          /       \.
            // const(h) int     addr byref
            //
            // <BUGNUM> VSW 318822 </BUGNUM>
            //
            // So here we decide to make the resulting type to be a native int.

            // Insert an explicit upcast if needed.
            op1 = *pOp1 = impImplicitIorI4Cast(op1, TYP_I_IMPL, fUnsigned);

            type = TYP_I_IMPL;
        }
        else
        {
            // byref - [native] int => gives a byref
            assert(op1->TypeIs(TYP_BYREF) && genActualTypeIsIntOrI(op2));

            // Insert an explicit upcast if needed.
            op2 = *pOp2 = impImplicitIorI4Cast(op2, TYP_I_IMPL, fUnsigned);

            type = TYP_BYREF;
        }
    }
    else if ((oper == GT_ADD) && (op1->TypeIs(TYP_BYREF) || op2->TypeIs(TYP_BYREF)))
    {
        // byref + [native] int => gives a byref
        // (or)
        // [native] int + byref => gives a byref

        // Only one can be a byref : byref op byref not allowed.
        assert(op1->TypeIs(TYP_BYREF) || op2->TypeIs(TYP_BYREF));
        assert(genActualTypeIsIntOrI(op1) || genActualTypeIsIntOrI(op2));

        // Insert explicit upcasts if needed.
        op1 = *pOp1 = impImplicitIorI4Cast(op1, TYP_I_IMPL, fUnsigned);
        op2 = *pOp2 = impImplicitIorI4Cast(op2, TYP_I_IMPL, fUnsigned);

        type = TYP_BYREF;
    }
#ifdef TARGET_64BIT
    else if ((genActualType(op1) == TYP_I_IMPL) || (genActualType(op2) == TYP_I_IMPL))
    {
        assert(!varTypeIsFloating(op1) && !varTypeIsFloating(op2));

        // int + long => gives long
        // long + int => gives long
        // We get this because in the IL the long isn't Int64, it's just IntPtr.
        // Insert explicit upcasts if needed.
        if (genActualType(op1) != TYP_I_IMPL)
        {
            // insert an explicit upcast
            op1 = gtNewCastNode(TYP_I_IMPL, op1, fUnsigned, TYP_I_IMPL);
        }
        else if (genActualType(op2) != TYP_I_IMPL)
        {
            // insert an explicit upcast
            op2 = gtNewCastNode(TYP_I_IMPL, op2, fUnsigned, TYP_I_IMPL);
        }

        if (opts.OptimizationEnabled())
        {
            op1 = gtFoldExpr(op1);
            op2 = gtFoldExpr(op2);
        }
        *pOp1 = op1;
        *pOp2 = op2;

        type = TYP_I_IMPL;
    }
#else  // 32-bit TARGET
    else if ((genActualType(op1) == TYP_LONG) || (genActualType(op2) == TYP_LONG))
    {
        assert(!varTypeIsFloating(op1) && !varTypeIsFloating(op2));

        // int + long => gives long
        // long + int => gives long

        type = TYP_LONG;
    }
#endif // TARGET_64BIT
    else
    {
        // int + int => gives an int
        assert((genActualType(op1) != TYP_BYREF) && (genActualType(op2) != TYP_BYREF));
        assert((genActualType(op1) == genActualType(op2)) || (varTypeIsFloating(op1) && varTypeIsFloating(op2)));

        type = genActualType(op1);

        // If both operands are TYP_FLOAT, then leave it as TYP_FLOAT. Otherwise, turn floats into doubles
        if (varTypeIsFloating(type) && (op2->TypeGet() != type))
        {
            op1 = *pOp1 = impImplicitR4orR8Cast(op1, TYP_DOUBLE);
            op2 = *pOp2 = impImplicitR4orR8Cast(op2, TYP_DOUBLE);

            type = TYP_DOUBLE;
        }
    }

    assert(TypeIs(type, TYP_BYREF, TYP_DOUBLE, TYP_FLOAT, TYP_LONG, TYP_INT));
    return type;
}

//------------------------------------------------------------------------
// impOptimizeCastClassOrIsInst: attempt to resolve a cast when jitting
//
// Arguments:
//   op1 - value to cast
//   pResolvedToken - resolved token for type to cast to
//   isCastClass - true if this is a castclass, false if isinst
//
// Return Value:
//   tree representing optimized cast, or null if no optimization possible

GenTree* Compiler::impOptimizeCastClassOrIsInst(GenTree* op1, CORINFO_RESOLVED_TOKEN* pResolvedToken, bool isCastClass)
{
    assert(op1->TypeIs(TYP_REF));

    // Don't optimize for minopts or debug codegen.
    if (opts.OptimizationDisabled())
    {
        return nullptr;
    }

    CORINFO_CLASS_HANDLE toClass = pResolvedToken->hClass;
    if (info.compCompHnd->getExactClasses(toClass, 0, nullptr) == 0)
    {
        JITDUMP("\nClass %p (%s) can never be allocated\n", dspPtr(toClass), eeGetClassName(toClass));

        if (!isCastClass)
        {
            JITDUMP("Cast will fail, optimizing to return null\n");

            // If the cast was fed by a box, we can remove that too.
            if (op1->IsBoxedValue())
            {
                JITDUMP("Also removing upstream box\n");
                gtTryRemoveBoxUpstreamEffects(op1);
            }

            if (gtTreeHasSideEffects(op1, GTF_SIDE_EFFECT))
            {
                impAppendTree(op1, CHECK_SPILL_ALL, impCurStmtDI);
            }
            return gtNewNull();
        }

        JITDUMP("Cast will always throw, but not optimizing yet\n");
    }

    // See what we know about the type of the object being cast.
    bool                 isExact   = false;
    bool                 isNonNull = false;
    CORINFO_CLASS_HANDLE fromClass = gtGetClassHandle(op1, &isExact, &isNonNull);

    if (fromClass != nullptr)
    {
        JITDUMP("\nConsidering optimization of %s from %s%p (%s) to %p (%s)\n", isCastClass ? "castclass" : "isinst",
                isExact ? "exact " : "", dspPtr(fromClass), eeGetClassName(fromClass), dspPtr(toClass),
                eeGetClassName(toClass));

        // Perhaps we know if the cast will succeed or fail.
        TypeCompareState castResult = info.compCompHnd->compareTypesForCast(fromClass, toClass);

        if (castResult == TypeCompareState::Must)
        {
            // Cast will succeed, result is simply op1.
            JITDUMP("Cast will succeed, optimizing to simply return input\n");
            return op1;
        }
        else if (castResult == TypeCompareState::MustNot)
        {
            // See if we can sharpen exactness by looking for final classes
            if (!isExact)
            {
                isExact = info.compCompHnd->isExactType(fromClass);
            }

            // Cast to exact type will fail. Handle case where we have
            // an exact type (that is, fromClass is not a subtype)
            // and we're not going to throw on failure.
            if (isExact && !isCastClass)
            {
                JITDUMP("Cast will fail, optimizing to return null\n");

                // If the cast was fed by a box, we can remove that too.
                if (op1->IsBoxedValue())
                {
                    JITDUMP("Also removing upstream box\n");
                    gtTryRemoveBoxUpstreamEffects(op1);
                }

                if (gtTreeHasSideEffects(op1, GTF_SIDE_EFFECT))
                {
                    impAppendTree(op1, CHECK_SPILL_ALL, impCurStmtDI);
                }
                return gtNewNull();
            }
            else if (isExact)
            {
                JITDUMP("Not optimizing failing castclass (yet)\n");
            }
            else
            {
                JITDUMP("Can't optimize since fromClass is inexact\n");
            }
        }
        else
        {
            JITDUMP("Result of cast unknown, must generate runtime test\n");
        }
    }
    else
    {
        JITDUMP("\nCan't optimize since fromClass is unknown\n");
    }

    return nullptr;
}

//------------------------------------------------------------------------
// impMatchIsInstBooleanConversion: Match IL to determine whether an isinst IL
// instruction is used for a simple boolean check.
//
// Arguments:
//   codeAddr - IL after the isinst
//   codeEndp - End of IL code stream
//   consumed - [out] If this function returns true, set to the number of IL
//              bytes to consume to create the boolean check
//
// Return Value:
//   True if the isinst is used as a boolean check; otherwise false.
//
// Remarks:
//   The isinst instruction is specced to return the original object refernce
//   when the type check succeeds. However, in many cases it is used strictly
//   as a boolean type check (if (x is Foo) for example). In those cases it is
//   beneficial for the JIT if we avoid creating QMARKs returning the object
//   itself which may disable some important optimization in some cases.
//
bool Compiler::impMatchIsInstBooleanConversion(const BYTE* codeAddr, const BYTE* codeEndp, int* consumed)
{
    OPCODE nextOpcode = impGetNonPrefixOpcode(codeAddr, codeEndp);
    switch (nextOpcode)
    {
        case CEE_BRFALSE:
        case CEE_BRFALSE_S:
        case CEE_BRTRUE:
        case CEE_BRTRUE_S:
            // BRFALSE/BRTRUE importation are expected to transparently handle
            // that the created tree is a TYP_INT instead of TYP_REF, so we do
            // not consume them here.
            *consumed = 0;
            return true;
        case CEE_LDNULL:
            nextOpcode = impGetNonPrefixOpcode(codeAddr + 1, codeEndp);
            if (nextOpcode == CEE_CGT_UN)
            {
                *consumed = 3;
                return true;
            }
            return false;
        default:
            return false;
    }
}

//------------------------------------------------------------------------
// impCastClassOrIsInstToTree: build and import castclass/isinst
//
// Arguments:
//   op1 - value to cast
//   op2 - type handle for type to cast to
//   pResolvedToken - resolved token from the cast operation
//   isCastClass - true if this is castclass, false means isinst
//   booleanCheck - [in, out] If true, allow creating a boolean-returning check
//                  instead of returning the object reference. Set to false if this function
//                  was not able to create a boolean check.
//
// Return Value:
//   Tree representing the cast
//
// Notes:
//   May expand into a series of runtime checks or a helper call.
//
GenTree* Compiler::impCastClassOrIsInstToTree(GenTree*                op1,
                                              GenTree*                op2,
                                              CORINFO_RESOLVED_TOKEN* pResolvedToken,
                                              bool                    isCastClass,
                                              bool*                   booleanCheck,
                                              IL_OFFSET               ilOffset)
{
    assert(op1->TypeIs(TYP_REF));

    // Optimistically assume the jit should expand this as an inline test
    bool isClassExact = info.compCompHnd->isExactType(pResolvedToken->hClass);

    // ECMA-335 III.4.3:  If typeTok is a nullable type, Nullable<T>, it is interpreted as "boxed" T
    // We can convert constant-ish tokens of nullable to its underlying type.
    // However, when the type is shared generic parameter like Nullable<Struct<__Canon>>, the actual type will require
    // runtime lookup. It's too complex to add another level of indirection in op2, fallback to the cast helper instead.
    if (isClassExact && !eeIsSharedInst(pResolvedToken->hClass))
    {
        CORINFO_CLASS_HANDLE hClass = info.compCompHnd->getTypeForBox(pResolvedToken->hClass);
        if (hClass != pResolvedToken->hClass)
        {
            bool runtimeLookup;
            pResolvedToken->hClass = hClass;
            op2                    = impTokenToHandle(pResolvedToken, &runtimeLookup);
            assert(!runtimeLookup);
        }
    }

    const CorInfoHelpFunc helper = info.compCompHnd->getCastingHelper(pResolvedToken, isCastClass);

    bool       shouldExpandEarly = false;
    const bool tooManyLocals     = (((op1->gtFlags & GTF_GLOB_EFFECT) != 0) && lvaHaveManyLocals());
    if (isClassExact && opts.OptimizationEnabled() && !compCurBB->isRunRarely() && !tooManyLocals)
    {
        // TODO-InlineCast: Fix size regressions for these two cases if they're moved to the
        // late cast expansion path and remove this early expansion entirely.
        if (helper == CORINFO_HELP_ISINSTANCEOFCLASS)
        {
            shouldExpandEarly = true;
        }
        else if (helper == CORINFO_HELP_ISINSTANCEOFARRAY && !op2->IsIconHandle(GTF_ICON_CLASS_HDL))
        {
            shouldExpandEarly = true;
        }
    }

    if (!shouldExpandEarly)
    {
        JITDUMP("\nImporting %s as call\n", isCastClass ? "castclass" : "isinst");

        // If we CSE this class handle we prevent assertionProp from making SubType assertions
        // so instead we force the CSE logic to not consider CSE-ing this class handle.
        //
        op2->gtFlags |= GTF_DONT_CSE;
        GenTreeCall* call          = gtNewHelperCallNode(helper, TYP_REF, op2, op1);
        call->gtCastHelperILOffset = ilOffset;

        // Instrument this castclass/isinst
        if ((JitConfig.JitClassProfiling() > 0) && impIsCastHelperEligibleForClassProbe(call) && !isClassExact &&
            !compCurBB->isRunRarely())
        {
            // It doesn't make sense to instrument "x is T" or "(T)x" for shared T
            if (!eeIsSharedInst(pResolvedToken->hClass))
            {
                HandleHistogramProfileCandidateInfo* pInfo =
                    new (this, CMK_Inlining) HandleHistogramProfileCandidateInfo;
                pInfo->ilOffset                             = ilOffset;
                pInfo->probeIndex                           = info.compHandleHistogramProbeCount++;
                call->gtHandleHistogramProfileCandidateInfo = pInfo;
                compCurBB->SetFlags(BBF_MAY_HAVE_HISTOGRAM_PROFILE);
            }
        }
        else
        {
            // Leave a note for fgLateCastExpand to expand this helper call
            call->gtCallMoreFlags |= GTF_CALL_M_CAST_CAN_BE_EXPANDED;
            call->gtCastHelperILOffset = ilOffset;
        }

        *booleanCheck = false;
        return call;
    }

    JITDUMP("\nExpanding isinst inline\n");

    impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("bubbling "));

    // Now we import it as two QMark nodes representing this:
    //
    //  tmp = op1;
    //  if (tmp != null) // condNull
    //  {
    //      if (tmp->pMT == op2) // condMT
    //          result = tmp;
    //      else
    //          result = null;
    //  }
    //  else
    //      result = null;
    //
    // When a boolean check is possible we create 1/0 instead of tmp/null.

    // Spill op1 if it's a complex expression
    GenTree* op1Clone;
    op1 = impCloneExpr(op1, &op1Clone, CHECK_SPILL_ALL, nullptr DEBUGARG("ISINST eval op1"));

    GenTreeOp* condNull = gtNewOperNode(GT_EQ, TYP_INT, gtClone(op1), gtNewNull());
    GenTreeOp* condMT   = gtNewOperNode(GT_NE, TYP_INT, gtNewMethodTableLookup(op1Clone), op2);

    GenTreeQmark* qmarkResult;

    if (*booleanCheck)
    {
        GenTreeQmark* qmarkMT =
            gtNewQmarkNode(TYP_INT, condMT,
                           gtNewColonNode(TYP_INT, gtNewZeroConNode(TYP_INT), gtNewOneConNode(TYP_INT)));
        qmarkResult = gtNewQmarkNode(TYP_INT, condNull, gtNewColonNode(TYP_INT, gtNewZeroConNode(TYP_INT), qmarkMT));
    }
    else
    {
        GenTreeQmark* qmarkMT = gtNewQmarkNode(TYP_REF, condMT, gtNewColonNode(TYP_REF, gtNewNull(), gtClone(op1)));
        qmarkResult           = gtNewQmarkNode(TYP_REF, condNull, gtNewColonNode(TYP_REF, gtNewNull(), qmarkMT));
    }

    // Make QMark node a top level node by spilling it.
    const unsigned result = lvaGrabTemp(true DEBUGARG("spilling qmarkNull"));
    impStoreToTemp(result, qmarkResult, CHECK_SPILL_NONE);

    if (!*booleanCheck)
    {
        // See also gtGetHelperCallClassHandle where we make the same
        // determination for the helper call variants.
        lvaSetClass(result, pResolvedToken->hClass);
    }

    return gtNewLclvNode(result, qmarkResult->TypeGet());
}

#ifndef DEBUG
#define assertImp(cond) ((void)0)
#else
#define assertImp(cond)                                                                                                \
    do                                                                                                                 \
    {                                                                                                                  \
        if (!(cond))                                                                                                   \
        {                                                                                                              \
            const int cchAssertImpBuf = 600;                                                                           \
            char*     assertImpBuf    = (char*)_alloca(cchAssertImpBuf);                                               \
            _snprintf_s(assertImpBuf, cchAssertImpBuf, cchAssertImpBuf - 1,                                            \
                        "%s : Possibly bad IL with CEE_%s at offset %04Xh (op1=%s op2=%s stkDepth=%d)", #cond,         \
                        impCurOpcName, impCurOpcOffs, op1 ? varTypeName(op1->TypeGet()) : "NULL",                      \
                        op2 ? varTypeName(op2->TypeGet()) : "NULL", stackState.esStackDepth);                          \
            assertAbort(assertImpBuf, __FILE__, __LINE__);                                                             \
        }                                                                                                              \
    } while (0)
#endif // DEBUG

//------------------------------------------------------------------------
// impBlockIsInALoop: check if a block might be in a loop
//
// Arguments:
//    block - block to check
//
// Returns:
//    true if the block might be in a loop.
//
// Notes:
//    Conservatively correct; may return true for some blocks that are
//    not actually in loops.
//
bool Compiler::impBlockIsInALoop(BasicBlock* block)
{
    return (compIsForInlining() && impInlineInfo->iciBlock->HasFlag(BBF_BACKWARD_JUMP)) ||
           block->HasFlag(BBF_BACKWARD_JUMP);
}

//------------------------------------------------------------------------
// impMatchTaskAwaitPattern:
//   Check if a method call starts an a task await pattern that can be
//   optimized for runtime async
//
// Arguments:
//   codeAddr    - IL after call[virt]     NB: pointing at unconsumed token.
//   codeEndp    - End of IL code stream
//   configVal   - [out] set to 0 or 1, accordingly, if we saw ConfigureAwait(0|1)
//   awaitOffset - [out] IL offset of await call
//
// Returns:
//    nullptr if we did not recognise an Await pattern that we can optimize
//    Otherwise returns position at the end of the Await pattern with one token left unconsumed.
//
const BYTE* Compiler::impMatchTaskAwaitPattern(const BYTE* codeAddr,
                                               const BYTE* codeEndp,
                                               int*        configVal,
                                               IL_OFFSET*  awaitOffset)
{
    // If we see the following code pattern in runtime async methods:
    //
    //    call[virt] <Method>
    //    [ OPTIONAL ]
    //    {
    //       [ OPTIONAL ]
    //       {
    //         stloc X;
    //         ldloca X
    //       }
    //       ldc.i4.0 / ldc.i4.1
    //       call[virt] <ConfigureAwait>
    //    }
    //    call       <Await>
    //
    // We emit an eqivalent of:
    //
    //    call[virt] <RtMethod>
    //
    //    where "RtMethod" is the runtime-async counterpart of a Task-returning method.
    //
    //  NOTE: we could potentially check if Method is not a thunk and, in cases when we can tell,
    //        bypass this optimization. Otherwise in a non-thunk case we would be
    //        replacing the pattern with a call to a thunk, which contains roughly the same code.

    const BYTE* nextOpcode = codeAddr + sizeof(mdToken);
    // There must be enough space after ldc for {call + tk + call + tk}
    if (nextOpcode + 2 * (1 + sizeof(mdToken)) < codeEndp)
    {
        // ConfigureAwait on a ValueTask will start with stloc/ldloca.
        // The longest encoding should fit in the length we asked for above.
        unsigned stlocNum = BAD_VAR_NUM;
        if (impMatchStlocLdloca(&nextOpcode, codeEndp, &stlocNum))
        {
            // locals match, but no space for ConfigureAwait call, this can't be await pattern
            if (nextOpcode + 2 * (1 + sizeof(mdToken)) >= codeEndp)
                return nullptr;
        }

        uint8_t nextOp     = getU1LittleEndian(nextOpcode);
        uint8_t nextNextOp = getU1LittleEndian(nextOpcode + 1);
        if ((nextOp != CEE_LDC_I4_0 && nextOp != CEE_LDC_I4_1) ||
            (nextNextOp != CEE_CALL && nextNextOp != CEE_CALLVIRT))
        {
            if (stlocNum != BAD_VAR_NUM)
            {
                // we had stloc/ldloca, we must see ConfigAwait
                return nullptr;
            }

            goto checkForAwait;
        }

        // check if the token after {ldc, call[virt]} is ConfigAwait
        CORINFO_RESOLVED_TOKEN nextCallTok;
        impResolveToken(nextOpcode + 2, &nextCallTok, CORINFO_TOKENKIND_Method);

        if (!eeIsIntrinsic(nextCallTok.hMethod) ||
            lookupNamedIntrinsic(nextCallTok.hMethod) != NI_System_Threading_Tasks_Task_ConfigureAwait)
        {
            if (stlocNum != BAD_VAR_NUM)
            {
                // we had stloc/ldloca, we must see ConfigAwait
                return nullptr;
            }

            goto checkForAwait;
        }

        *configVal = nextOp == CEE_LDC_I4_0 ? 0 : 1;
        // skip {ldc; call; <ConfigureAwait>}
        nextOpcode += 1 + 1 + sizeof(mdToken);
    }

checkForAwait:

    if ((nextOpcode + sizeof(mdToken) < codeEndp) && (getU1LittleEndian(nextOpcode) == CEE_CALL))
    {
        // resolve the next token
        CORINFO_RESOLVED_TOKEN nextCallTok;
        impResolveToken(nextOpcode + 1, &nextCallTok, CORINFO_TOKENKIND_Method);

        // check if it is an Await intrinsic
        if (eeIsIntrinsic(nextCallTok.hMethod) &&
            lookupNamedIntrinsic(nextCallTok.hMethod) == NI_System_Runtime_CompilerServices_AsyncHelpers_Await)
        {
            *awaitOffset = (IL_OFFSET)(nextOpcode - info.compCode);
            // yes, this is an Await
            // Consume the call opcode, but not the token.
            // The call importer always consumes one token before moving to the next opcode.
            return nextOpcode + 1;
        }
    }

    return nullptr;
}

//------------------------------------------------------------------------
// impMatchStlocLdloca:
//   Match stloc followed by ldloca, and return the local number if matched.
//
// Arguments:
//   codeAddr - IL pointer to first opcode
//   codeEndp - End of IL code stream
//   lclNum   - [out] local variable number if matched
//
// Returns:
//   True if the IL is a stloc followed by a ldloca; otherwise false.
//
bool Compiler::impMatchStlocLdloca(const BYTE** codeAddr, const BYTE* codeEndp, unsigned* lclNum)
{
    *lclNum          = BAD_VAR_NUM;
    const BYTE* code = *codeAddr;
    if (code >= codeEndp)
    {
        return false;
    }

    unsigned matchedLclNum = BAD_VAR_NUM;
    BYTE     opcode        = *code;
    code++;
    if ((opcode >= CEE_STLOC_0) && (opcode <= CEE_STLOC_3))
    {
        matchedLclNum = opcode - CEE_STLOC_0;
    }
    else if (opcode == CEE_STLOC_S)
    {
        if (code >= codeEndp)
        {
            return false;
        }

        matchedLclNum = *code;
        code++;
    }
    else if (opcode == CEE_PREFIX1)
    {
        if (code >= codeEndp)
        {
            return false;
        }

        uint16_t maybeStLocWide = (uint16_t)256 + *code;
        code++;
        if ((maybeStLocWide != CEE_STLOC) || (code + 1 >= codeEndp))
        {
            return false;
        }

        matchedLclNum = getU2LittleEndian(code);
        code += 2;
    }
    else
    {
        return false;
    }

    if (code >= codeEndp)
    {
        return false;
    }

    opcode = *code;
    code++;
    if (opcode == CEE_LDLOCA_S)
    {
        if (code >= codeEndp)
        {
            return false;
        }

        if (*code != matchedLclNum)
        {
            return false;
        }

        code++;
    }
    else if (opcode == CEE_PREFIX1)
    {
        if (code >= codeEndp)
        {
            return false;
        }

        uint16_t maybeLdLocaWide = (uint16_t)256 + *code;
        code++;
        if ((maybeLdLocaWide != CEE_LDLOCA) || (code + 1 >= codeEndp))
        {
            return false;
        }

        if (getU2LittleEndian(code) != matchedLclNum)
        {
            return false;
        }
        code += 2;
    }
    else
    {
        return false;
    }

    *lclNum   = matchedLclNum;
    *codeAddr = code;
    return true;
}

//------------------------------------------------------------------------
// impMatchAsyncVersionTailCall:
//   See if a call can be matched to be a tailcall in an async version.
//
// Arguments:
//   codeAddr        - IL pointer to first opcode
//   codeEndp        - End of IL code stream
//   prefixFlags     - [out] flags indicating the presence of specific prefixes
//   numBytesMatched - [out] number of bytes matched in the pattern
//
// Returns:
//   True if the IL is a tailcall in an async version; otherwise false.
//
bool Compiler::impMatchAsyncVersionTailCall(const BYTE* codeAddr,
                                            const BYTE* codeEndp,
                                            int*        prefixFlags,
                                            int*        numBytesMatched)
{
    const BYTE* nextOpcode = codeAddr;

    // Look for call; ret
    if ((nextOpcode < codeEndp) && (*nextOpcode == CEE_RET))
    {
        *numBytesMatched = 1;
        return true;
    }

    // Look for call; newobj ValueTask; ret
    if ((nextOpcode < codeEndp) && (*nextOpcode == CEE_NEWOBJ))
    {
        nextOpcode++;

        // Quick check for ret before we resolve the token
        if (nextOpcode + sizeof(mdToken) >= codeEndp || (*(nextOpcode + sizeof(mdToken)) != CEE_RET))
        {
            return false;
        }

        CORINFO_RESOLVED_TOKEN ctorTok;
        impResolveToken(nextOpcode, &ctorTok, CORINFO_TOKENKIND_NewObj);

        if (!eeIsIntrinsic(ctorTok.hMethod))
        {
            return false;
        }

        NamedIntrinsic ni = lookupNamedIntrinsic(ctorTok.hMethod);
        if ((ni != NI_System_Threading_Tasks_ValueTask__ctor) && (ni != NI_System_Threading_Tasks_ValueTask_1__ctor))
        {
            return false;
        }

        CORINFO_SIG_INFO sig;
        info.compCompHnd->getMethodSig(ctorTok.hMethod, &sig);

        if (sig.numArgs != 1)
        {
            return false;
        }

        if (info.compRetType != TYP_VOID)
        {
            // Since we validated above that this instance is being returned
            // this can only be ValueTask<T> at this point.
            assert((sig.sigInst.classInstCount == 1) && (sig.sigInst.methInstCount == 0));
            CORINFO_CLASS_HANDLE paramClass = info.compCompHnd->getArgClass(&sig, sig.args);
            if (paramClass == sig.sigInst.classInst[0])
            {
                // This is "class ValueTask<T> { ValueTask(T value) }" overload
                // which is not what we are looking for. That one gets folded
                // by impFoldAwaitedTopOfStack.
                return false;
            }
        }

        nextOpcode += sizeof(mdToken);
        nextOpcode++; // matched CEE_RET already

        JITDUMP("Matched \"return new ValueTask(TaskReturn())\"\n");
        *numBytesMatched = (int)(nextOpcode - codeAddr);
        return true;
    }

    // Look for call; stloc X; ldloca X; call AsTask(); ret
    unsigned vtLclNum;
    if (impMatchStlocLdloca(&nextOpcode, codeEndp, &vtLclNum))
    {
        if ((nextOpcode >= codeEndp) || (*nextOpcode != CEE_CALL))
        {
            return false;
        }

        nextOpcode++;

        // Quick check for ret before we resolve the token
        if (nextOpcode + sizeof(mdToken) >= codeEndp || (*(nextOpcode + sizeof(mdToken)) != CEE_RET))
        {
            return false;
        }

        CORINFO_RESOLVED_TOKEN callTok;
        impResolveToken(nextOpcode, &callTok, CORINFO_TOKENKIND_Method);

        if (!eeIsIntrinsic(callTok.hMethod))
        {
            return false;
        }

        NamedIntrinsic ni = lookupNamedIntrinsic(callTok.hMethod);
        if ((ni != NI_System_Threading_Tasks_ValueTask_AsTask) && (ni != NI_System_Threading_Tasks_ValueTask_1_AsTask))
        {
            return false;
        }

        nextOpcode += sizeof(mdToken);
        nextOpcode++; // matched CEE_RET already

        JITDUMP("Matched \"return ValueTaskReturn().AsTask()\"\n");
        *prefixFlags |= PREFIX_IS_ADAPTED_FROM_VALUETASK;
        *numBytesMatched = (int)(nextOpcode - codeAddr);
        return true;
    }

    return false;
}

// Import a direct address to a field in the row prefix or in a contiguous column.
GenTree* Compiler::impSoaFieldAddress(unsigned flags, unsigned fieldOffset, unsigned fieldSize)
{
    impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("SoA field operands"));
    GenTree* index = impPopStack().val;
    GenTree* array = impPopStack().val;
    return impSoaFieldAddress(flags, fieldOffset, fieldSize, array, index);
}

GenTree* Compiler::impSoaFieldAddress(unsigned flags, unsigned fieldOffset, unsigned fieldSize,
                                     GenTree* array, GenTree* index, unsigned raw)
{
    const var_types indexType = genActualType(index);
    unsigned arrayTemp = lvaGrabTemp(true DEBUGARG("SoA field array"));
    unsigned indexTemp = lvaGrabTemp(true DEBUGARG("SoA field index"));
    impStoreToTemp(arrayTemp, array, CHECK_SPILL_ALL);
    impStoreToTemp(indexTemp, index, CHECK_SPILL_ALL);

    const unsigned rowStride =
        ((flags & CORINFO_FLG_SOA_OFFSET_LOW_MASK) | ((flags & CORINFO_FLG_SOA_OFFSET_HIGH_MASK) >> 4)) * 4;
    const bool column = fieldOffset >= rowStride;
    const unsigned stride = column ? fieldSize : rowStride;
    const unsigned indexScale = stride == 8 ? 8 : 4;
    GenTree* address = gtNewArrayIndexAddr(gtNewLclvNode(arrayTemp, TYP_REF), gtNewLclvNode(indexTemp, indexType),
                                           indexScale == 8 ? TYP_LONG : TYP_INT, nullptr);
    if (stride != indexScale)
    {
        GenTree* nativeIndex = impImplicitIorI4Cast(gtNewLclvNode(indexTemp, indexType), TYP_I_IMPL);
        GenTree* adjustment =
            gtNewOperNode(GT_MUL, TYP_I_IMPL, nativeIndex, gtNewIconNode(stride - indexScale, TYP_I_IMPL));
        address = gtNewOperNode(GT_ADD, TYP_BYREF, address, adjustment);
    }
    if (fieldOffset != 0)
    {
        GenTree* offset = gtNewIconNode(fieldOffset, TYP_I_IMPL);
        if (column)
        {
            GenTree* length = gtNewArrLen(TYP_INT, gtNewLclvNode(arrayTemp, TYP_REF), OFFSETOF__CORINFO_Array__length);
            offset = gtNewOperNode(GT_MUL, TYP_I_IMPL, gtNewCastNode(TYP_I_IMPL, length, true, TYP_I_IMPL), offset);
        }
        address = gtNewOperNode(GT_ADD, TYP_BYREF, address, offset);
    }
    if (raw == BAD_VAR_NUM)
        return address;

    unsigned selected = lvaGrabTemp(true DEBUGARG("Mixed SoA reference field address"));
    impStoreToTemp(selected, impSelectSoaRefAddress(arrayTemp, address, raw, fieldOffset, true), CHECK_SPILL_ALL);
    return gtNewLclvNode(selected, TYP_BYREF);
}

GenTree* Compiler::impSelectSoaRefAddress(unsigned array, GenTree* logical, unsigned raw, unsigned offset, bool checkNull)
{
    assert(raw != BAD_VAR_NUM);
    GenTree* ordinary = gtNewLclvNode(raw, TYP_BYREF);
    if (offset != 0)
        ordinary = gtNewOperNode(GT_ADD, TYP_BYREF, ordinary, gtNewIconNode(offset, TYP_I_IMPL));
    if (checkNull)
        ordinary = gtNewOperNode(GT_COMMA, TYP_BYREF, gtNewNullCheck(gtNewLclvNode(raw, TYP_BYREF)), ordinary);

    // A successful logical capture always has a non-null array. Keep all
    // array-dependent calculations inside the logical arm of the expression.
    GenTree* isLogical = gtNewOperNode(GT_NE, TYP_INT, gtNewLclvNode(array, TYP_REF), gtNewNull());
    return gtNewQmarkNode(TYP_BYREF, isLogical, gtNewColonNode(TYP_BYREF, logical, ordinary));
}

// Import a by-value access to a prototype SoA array.
GenTree* Compiler::impSoaArrayAccess(CORINFO_CLASS_HANDLE elementClass, unsigned flags, bool store)
{
    // Evaluate the IL operands before the array access can throw.
    impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("SoA array operands"));
    GenTree* value = store ? impPopStack().val : nullptr;
    GenTree* index = impPopStack().val;
    GenTree* array = impPopStack().val;
    return impSoaArrayAccess(elementClass, flags, array, index, value);
}

// Decode the segment layout published by the VM for an eligible element type.
unsigned Compiler::impGetSoaSegments(CORINFO_CLASS_HANDLE elementClass,
                                     unsigned flags,
                                     unsigned* segmentWidths,
                                     unsigned& rowSize,
                                     uint32_t& wideFields)
{
    unsigned columnWidths[32] = {};
    wideFields = 0;
    rowSize = info.compCompHnd->getClassSize(elementClass);
    const unsigned coldRowSize =
        ((flags & CORINFO_FLG_SOA_OFFSET_LOW_MASK) | ((flags & CORINFO_FLG_SOA_OFFSET_HIGH_MASK) >> 4)) * 4;
    assert(rowSize <= 128 && rowSize % 4 == 0 && coldRowSize < rowSize);

    // Both VM and CoreLib use the managed field offsets as the segment prefixes.
    // The width of a column is its field size. A gap is a separate padding segment.
    const unsigned fieldCount = info.compCompHnd->getClassNumInstanceFields(elementClass);
    for (unsigned i = 0; i < fieldCount; i++)
    {
        CORINFO_FIELD_HANDLE field = info.compCompHnd->getFieldInClass(elementClass, i);
        CORINFO_CLASS_HANDLE fieldClass = nullptr;
        CorInfoType fieldType = info.compCompHnd->getFieldType(field, &fieldClass, elementClass);
        const unsigned offset = info.compCompHnd->getFieldOffset(field);
        const bool wide = fieldType == CORINFO_TYPE_LONG || fieldType == CORINFO_TYPE_DOUBLE;
        const unsigned size =
            fieldType == CORINFO_TYPE_VALUECLASS ? info.compCompHnd->getClassSize(fieldClass) : (wide ? 8 : 4);
        if (wide || size == 16)
        {
            // Eligible 16-byte value-type fields are decimal. Keep its two
            // eight-byte halves in the same transfer format as a long column.
            wideFields |= 1u << (offset / 4);
            if (size == 16)
                wideFields |= 1u << (offset / 4 + 2);
        }
        if (offset >= coldRowSize)
            columnWidths[offset / 4] = size;
    }

    // The ordinary prefix is contiguous. A 16-byte prefix can be moved in
    // two chunks regardless of how its individual fields are split.
    if (coldRowSize == 16)
        wideFields |= 0b0101;

    unsigned count = 0;
    for (unsigned prefix = 0; prefix < rowSize;)
    {
        unsigned width = prefix < coldRowSize ? coldRowSize : columnWidths[prefix / 4];
        if (width == 0)
        {
            // Coalesce contiguous padding into a segment, including explicit trailing Size.
            width = 4;
            while (prefix + width < rowSize && columnWidths[(prefix + width) / 4] == 0)
                width += 4;
        }

        segmentWidths[count++] = width;
        prefix += width;
    }
    return count;
}

void Compiler::impTransferSoaSegment(unsigned row, unsigned segment, unsigned prefix, unsigned width,
                                     uint32_t wideFields, bool store)
{
    for (unsigned offset = 0; offset < width;)
    {
        const unsigned fieldOffset = prefix + offset;
        const bool wide = (wideFields & (1u << (fieldOffset / 4))) != 0;
        const bool reference = fieldOffset % TARGET_POINTER_SIZE == 0 &&
            lvaGetDesc(row)->GetLayout()->IsGCRef(fieldOffset / TARGET_POINTER_SIZE);
        const var_types transferType = reference ? TYP_REF : wide ? TYP_LONG : TYP_INT;
        GenTree* address = gtNewLclvNode(segment, TYP_BYREF);
        if (offset != 0)
            address = gtNewOperNode(GT_ADD, TYP_BYREF, address, gtNewIconNode(offset, TYP_I_IMPL));

        GenTree* transfer;
        if (store)
        {
            GenTree* field = gtNewLclFldNode(row, transferType, fieldOffset);
            transfer = gtNewStoreIndNode(transferType, address, field, GTF_IND_NONFAULTING);
        }
        else
        {
            GenTree* field = gtNewIndir(transferType, address, GTF_IND_NONFAULTING);
            transfer = gtNewStoreLclFldNode(row, transferType, fieldOffset, field);
        }
        impAppendTree(transfer, CHECK_SPILL_ALL, impCurStmtDI);
        offset += reference ? TARGET_POINTER_SIZE : wide ? 8 : 4;
    }
}

GenTree* Compiler::impSoaArrayAccess(CORINFO_CLASS_HANDLE elementClass, unsigned flags,
                                    GenTree* array, GenTree* index, GenTree* value, unsigned raw)
{
    const bool knownSoa = raw == BAD_VAR_NUM;
    const bool store = value != nullptr;
    unsigned arrayTemp = lvaGrabTemp(true DEBUGARG("SoA array"));
    impStoreToTemp(arrayTemp, array, CHECK_SPILL_ALL);

    unsigned rowTemp = lvaGrabTemp(true DEBUGARG("SoA row value"));
    lvaSetStruct(rowTemp, elementClass, false);
#if FEATURE_IMPLICIT_BYREFS
    lvaGetDesc(rowTemp)->lvSoaRowLoad = !store;
#endif
    if (store)
    {
        impStoreToTemp(rowTemp, value, CHECK_SPILL_ALL);
    }

    unsigned rowSize;
    unsigned segmentWidths[32];
    uint32_t wideFields;
    unsigned segmentCount = impGetSoaSegments(elementClass, flags, segmentWidths, rowSize, wideFields);

    // Preserve a narrow int index for range analysis. Widen only for the address arithmetic.
    const var_types indexType = genActualType(index);
    unsigned indexTemp = lvaGrabTemp(true DEBUGARG("SoA row index"));
    impStoreToTemp(indexTemp, index, CHECK_SPILL_ALL);

    unsigned firstAddressTemp = lvaGrabTemp(true DEBUGARG("SoA checked data address"));
    unsigned lengthTemp = BAD_VAR_NUM;
    if (knownSoa)
    {
        // Share the length and bounds check across segments. Leave each index * width
        // as a single term so lowering can use scaled addressing where possible.
        GenTree* length = gtNewArrLen(TYP_INT, gtNewLclvNode(arrayTemp, TYP_REF), OFFSETOF__CORINFO_Array__length);
        lengthTemp = lvaGrabTemp(true DEBUGARG("SoA array length"));
        impStoreToTemp(lengthTemp, length, CHECK_SPILL_ALL);
        GenTree* limit = gtNewLclvNode(lengthTemp, TYP_INT);
        if (indexType != TYP_INT)
            limit = gtNewCastNode(TYP_I_IMPL, limit, true, TYP_I_IMPL);
        auto* check = new (this, GT_BOUNDS_CHECK) GenTreeBoundsChk(gtNewLclvNode(indexTemp, indexType), limit, SCK_RNGCHK_FAIL);
        check->gtInxType = TYP_INT;
        impAppendTree(check, CHECK_SPILL_ALL, impCurStmtDI);
        GenTree* data = gtNewOperNode(GT_ADD, TYP_BYREF, gtNewLclvNode(arrayTemp, TYP_REF),
                                      gtNewIconNode(OFFSETOF__CORINFO_Array__data, TYP_I_IMPL));
        impStoreToTemp(firstAddressTemp, data, CHECK_SPILL_ALL);
    }
    else
    {
        GenTree* checkedAddress = gtNewArrayIndexAddr(gtNewLclvNode(arrayTemp, TYP_REF),
                                                      gtNewLclvNode(indexTemp, indexType), TYP_INT, nullptr);
        checkedAddress = impSelectSoaRefAddress(arrayTemp, checkedAddress, raw, 0, true);
        impStoreToTemp(firstAddressTemp, checkedAddress, CHECK_SPILL_ALL);
    }

    unsigned prefix = 0;
    for (unsigned segment = 0; segment < segmentCount; segment++)
    {
        const unsigned width = segmentWidths[segment];
        GenTree* address = gtNewLclvNode(firstAddressTemp, TYP_BYREF);
        if (prefix != 0)
        {
            GenTree* length = knownSoa
                                  ? static_cast<GenTree*>(gtNewLclvNode(lengthTemp, TYP_INT))
                                  : gtNewArrLen(TYP_INT, gtNewLclvNode(arrayTemp, TYP_REF), OFFSETOF__CORINFO_Array__length);
            GenTree* nativeLength = gtNewCastNode(TYP_I_IMPL, length, true, TYP_I_IMPL);
            GenTree* offset = gtNewOperNode(GT_MUL, TYP_I_IMPL, nativeLength, gtNewIconNode(prefix, TYP_I_IMPL));
            address = gtNewOperNode(GT_ADD, TYP_BYREF, address, offset);
        }
        const unsigned scale = knownSoa ? width : width - 4;
        if (scale != 0)
        {
            // The mixed-layout checked address already includes index * 4.
            GenTree* nativeIndex = impImplicitIorI4Cast(gtNewLclvNode(indexTemp, indexType), TYP_I_IMPL);
            GenTree* adjustment = gtNewOperNode(GT_MUL, TYP_I_IMPL, nativeIndex, gtNewIconNode(scale, TYP_I_IMPL));
            address = gtNewOperNode(GT_ADD, TYP_BYREF, address, adjustment);
        }
        if ((raw != BAD_VAR_NUM) && (prefix != 0 || width != 4))
            address = impSelectSoaRefAddress(arrayTemp, address, raw, prefix, false);
        unsigned segmentTemp = lvaGrabTemp(true DEBUGARG("SoA segment address"));
        impStoreToTemp(segmentTemp, address, CHECK_SPILL_ALL);

        impTransferSoaSegment(rowTemp, segmentTemp, prefix, width, wideFields, store);
        prefix += width;
    }

    return store ? nullptr : gtNewLclvNode(rowTemp, TYP_STRUCT);
}

// Read or write a row through a strided view or precomputed segment bases.
GenTree* Compiler::impSoaStridedIntrinsic(NamedIntrinsic intrinsic, CORINFO_SIG_INFO* sig)
{
    assert(sig->sigInst.methInstCount == 1);
    CORINFO_CLASS_HANDLE element = sig->sigInst.methInst[0];
    unsigned flags = info.compCompHnd->getClassAttribs(element);
    if (IsAot() || (flags & CORINFO_FLG_SOA_PROTOTYPE) == 0)
        return nullptr;

    bool store = intrinsic == NI_System_Array_WriteSoaStrided;
    bool prepared = intrinsic == NI_System_Array_ReadSoaPrepared;
    assert(sig->numArgs == ((prepared || store) ? 5u : 4u));

    unsigned rowSize;
    unsigned widths[32];
    uint32_t wideFields;
    unsigned count = impGetSoaSegments(element, flags, widths, rowSize, wideFields);
    if (prepared && count >= sig->numArgs)
        return nullptr;

    impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("SoA stride arguments"));

    unsigned args[5];
    for (unsigned i = sig->numArgs; i != 0; i--)
    {
        GenTree* value = impPopStack().val;
        args[i - 1] = lvaGrabTemp(true DEBUGARG("SoA stride argument"));
        if (store && i == 5)
            lvaSetStruct(args[i - 1], element, false);
        impStoreToTemp(args[i - 1], value, CHECK_SPILL_ALL);
    }

    auto nativeArg = [&](unsigned i) {
        return gtNewCastNode(TYP_I_IMPL, gtNewLclvNode(args[i], TYP_INT), false, TYP_I_IMPL);
    };
    auto scaled = [&](GenTree* base, unsigned factor) -> GenTree* {
        return gtNewOperNode(GT_MUL, TYP_I_IMPL, base, gtNewIconNode(factor, TYP_I_IMPL));
    };
    unsigned row;
    if (store)
        row = args[4];
    else
    {
        row = lvaGrabTemp(true DEBUGARG("SoA strided row"));
        lvaSetStruct(row, element, false);
    }

    unsigned columnIndex = args[1];
    unsigned rowAddress = args[0];
    if (!prepared)
    {
        GenTree* rowIndex = gtNewOperNode(GT_AND, TYP_I_IMPL, nativeArg(1), nativeArg(3));
        GenTree* columnMask = gtNewOperNode(GT_NOT, TYP_I_IMPL, nativeArg(3));
        columnIndex = lvaGrabTemp(true DEBUGARG("SoA stride column index"));
        impStoreToTemp(columnIndex, gtNewOperNode(GT_AND, TYP_I_IMPL, nativeArg(1), columnMask), CHECK_SPILL_ALL);

        rowAddress = lvaGrabTemp(true DEBUGARG("SoA stride row address"));
        GenTree* address =
            gtNewOperNode(GT_ADD, TYP_BYREF, gtNewLclvNode(args[0], TYP_BYREF), scaled(rowIndex, rowSize));
        impStoreToTemp(rowAddress, address, CHECK_SPILL_ALL);
    }

    unsigned prefix = 0;
    for (unsigned i = 0; i < count; i++)
    {
        const unsigned width = widths[i];
        GenTree* index = prepared ? static_cast<GenTree*>(nativeArg(0)) : gtNewLclvNode(columnIndex, TYP_I_IMPL);
        GenTree* indexBytes = scaled(index, width);
        GenTree* delta = indexBytes;
        if (!prepared && prefix != 0)
            delta = gtNewOperNode(GT_ADD, TYP_I_IMPL, scaled(nativeArg(2), prefix), indexBytes);
        GenTree* data = gtNewLclvNode(prepared ? args[i + 1] : rowAddress, TYP_BYREF);
        GenTree* segmentAddress = gtNewOperNode(GT_ADD, TYP_BYREF, data, delta);
        unsigned segment = lvaGrabTemp(true DEBUGARG("SoA strided segment"));
        impStoreToTemp(segment, segmentAddress, CHECK_SPILL_ALL);
        impTransferSoaSegment(row, segment, prefix, width, wideFields, store);
        prefix += width;
    }

    return store ? gtNewNothingNode() : gtNewLclvNode(row, TYP_STRUCT);
}

/*****************************************************************************
 *  Import the instr for the given basic block
 */
static unsigned GetSoaRefLocalStore(const BYTE* code, const BYTE* end, unsigned* size)
{
    if (code < end)
    {
        if (*code >= CEE_STLOC_0 && *code <= CEE_STLOC_3)
        {
            *size = 1;
            return *code - CEE_STLOC_0;
        }
        if (*code == CEE_STLOC_S && end - code >= 2)
        {
            *size = 2;
            return getU1LittleEndian(code + 1);
        }
        if (*code == CEE_PREFIX1 && end - code >= 4 && code[1] + 256 == CEE_STLOC)
        {
            *size = 4;
            return getU2LittleEndian(code + 2);
        }
    }
    return BAD_VAR_NUM;
}

struct SoaRefValueLoad
{
    unsigned number = BAD_VAR_NUM;
    unsigned size = 0;
    bool parameter = false;
};

static SoaRefValueLoad GetSoaRefValueLoad(const BYTE* code, const BYTE* end)
{
    if (code < end)
    {
        if (*code >= CEE_LDLOC_0 && *code <= CEE_LDLOC_3)
            return {static_cast<unsigned>(*code - CEE_LDLOC_0), 1, false};
        if (*code >= CEE_LDARG_0 && *code <= CEE_LDARG_3)
            return {static_cast<unsigned>(*code - CEE_LDARG_0), 1, true};
        if (end - code >= 2 && (*code == CEE_LDLOC_S || *code == CEE_LDARG_S))
            return {getU1LittleEndian(code + 1), 2, *code == CEE_LDARG_S};
        if (*code == CEE_PREFIX1 && end - code >= 4 &&
            (code[1] + 256 == CEE_LDLOC || code[1] + 256 == CEE_LDARG))
            return {getU2LittleEndian(code + 2), 4, code[1] + 256 == CEE_LDARG};
    }
    return {};
}

static bool SoaBridgeReturnsRef(const CORINFO_CALL_INFO& bridge)
{
    return (bridge.sig.flags & CORINFO_SIGFLAG_SOA_REF_RESULT) != 0;
}

bool Compiler::impGetSoaRefBridge(const BYTE* call, const BYTE* end, CORINFO_CLASS_HANDLE* element,
                                 CORINFO_CALL_INFO* bridge, bool mixedResult, bool mixedArgs)
{
    if ((end - call < 1 + sizeof(mdToken)) || ((*call != CEE_CALL) && (*call != CEE_CALLVIRT)))
        return false;

    CORINFO_RESOLVED_TOKEN token;
    impResolveToken(call + 1, &token, CORINFO_TOKENKIND_Method);
    if ((info.compCompHnd->getMethodAttribs(token.hMethod) & CORINFO_FLG_SOA_ROW_REF_ENTRY) == 0)
        return false;

    const unsigned virtualFlag = *call == CEE_CALLVIRT ? CORINFO_CALLINFO_CALLVIRT : 0;
    eeGetCallInfo(&token, nullptr, static_cast<CORINFO_CALLINFO_FLAGS>(
                      CORINFO_CALLINFO_SECURITYCHECKS | CORINFO_CALLINFO_SOA_ROW_REF | virtualFlag |
                      (mixedResult ? CORINFO_CALLINFO_SOA_MIXED_RESULT : 0) |
                      (mixedArgs ? CORINFO_CALLINFO_SOA_MIXED_ARGS : 0)),
                  bridge);
    const bool hasReceiver = (bridge->methodFlags & CORINFO_FLG_SOA_ROW_REF_RECEIVER) != 0;
    const bool isDelegate = (bridge->methodFlags & CORINFO_FLG_SOA_ROW_REF_DELEGATE) != 0;
    const bool returnsRef = SoaBridgeReturnsRef(*bridge);
    const bool hasValueArg = (bridge->sig.flags & CORINFO_SIGFLAG_SOA_VALUE_ARG) != 0;
    const bool hasSecondRef = (bridge->sig.flags & CORINFO_SIGFLAG_SOA_SECOND_REF_ARG) != 0;
    const unsigned expectedArgs = 2 + hasReceiver + hasValueArg + 2 * hasSecondRef + returnsRef + mixedResult + 2 * mixedArgs;
    if ((bridge->methodFlags & CORINFO_FLG_SOA_ROW_REF_BRIDGE) == 0 ||
        (bridge->accessAllowed != CORINFO_ACCESS_ALLOWED) ||
        (((bridge->sig.flags & CORINFO_SIGFLAG_SOA_MIXED_RESULT) != 0) != mixedResult) ||
        (((bridge->sig.flags & CORINFO_SIGFLAG_SOA_MIXED_ARGS) != 0) != mixedArgs) ||
        (bridge->kind != CORINFO_CALL && ((!hasReceiver && !isDelegate) || bridge->kind != CORINFO_VIRTUALCALL_LDVIRTFTN)) ||
        ((bridge->sig.callConv & ~CORINFO_CALLCONV_SOA_VALUE_FIRST) != CORINFO_CALLCONV_DEFAULT) ||
        (bridge->sig.numArgs != expectedArgs))
        return false;

    CORINFO_ARG_LIST_HANDLE arrayArg = bridge->sig.args;
    if (hasReceiver)
        arrayArg = info.compCompHnd->getArgNext(arrayArg);
    CORINFO_CLASS_HANDLE array = info.compCompHnd->getArgClass(&bridge->sig, arrayArg);
    if ((array == nullptr) || (returnsRef && array != bridge->sig.retTypeClass) ||
        (info.compCompHnd->getChildType(array, element) != CORINFO_TYPE_VALUECLASS))
        return false;

    return (info.compCompHnd->getClassAttribs(*element) & CORINFO_FLG_SOA_PROTOTYPE) != 0;
}

GenTreeCall* Compiler::impBuildSoaRefBridgeCall(const CORINFO_CALL_INFO& bridge, unsigned array, unsigned index,
                                               GenTree* receiver, GenTree* value, bool isCallvirt,
                                               const SoaRefOperand* second, unsigned raw, bool deferDispatch,
                                               GenTree** logicalPreparation)
{
    const var_types retType = JITtype2varType(bridge.sig.retType);
    const bool hasReceiver = (bridge.methodFlags & CORINFO_FLG_SOA_ROW_REF_RECEIVER) != 0;
    const bool isDelegate = (bridge.methodFlags & CORINFO_FLG_SOA_ROW_REF_DELEGATE) != 0;
    const bool versioned = (bridge.methodFlags & CORINFO_FLG_SOA_ROW_REF_VERSIONED) != 0;

    if (receiver != nullptr)
    {
        unsigned temp = lvaGrabTemp(true DEBUGARG("SoA ref bridge receiver"));
        impStoreToTemp(temp, receiver, CHECK_SPILL_ALL);
        receiver = gtNewLclvNode(temp, TYP_REF);
    }
    if (value != nullptr)
    {
        const var_types type = genActualType(value);
        unsigned temp = lvaGrabTemp(true DEBUGARG("SoA ref bridge value argument"));
        impStoreToTemp(temp, value, CHECK_SPILL_ALL);
        value = gtNewLclvNode(temp, type);
    }

    GenTreeCall* call;
    if (bridge.kind == CORINFO_VIRTUALCALL_LDVIRTFTN)
    {
        assert(receiver != nullptr);
        CORINFO_CLASS_HANDLE declaringType = reinterpret_cast<CORINFO_CLASS_HANDLE>(
            reinterpret_cast<size_t>(bridge.contextHandle) & ~CORINFO_CONTEXTFLAGS_MASK);
        // Delegate instances of the same type can bind different methods.
        GenTree* lookupType = isDelegate ? gtNewIconNode(CORINFO_SOA_REF_UNCACHED_DELEGATE, TYP_I_IMPL)
                                         : gtNewIconEmbClsHndNode(declaringType);
        if (versioned && !isDelegate)
            lookupType = gtNewOperNode(GT_OR, TYP_I_IMPL, lookupType,
                                       gtNewIconNode(CORINFO_SOA_REF_VERSIONED_VIRTUAL_TAG, TYP_I_IMPL));
        GenTreeCall* lookup = gtNewVirtualFunctionLookupHelperCallNode(
            CORINFO_HELP_VIRTUAL_FUNC_PTR, TYP_I_IMPL, gtCloneExpr(receiver),
            gtNewIconEmbMethHndNode(bridge.hMethod), lookupType);
        unsigned temp = lvaGrabTemp(true DEBUGARG("SoA virtual bridge target"));
        lvaGetDesc(temp)->lvType = TYP_I_IMPL;
        GenTree* target = gtNewLclvNode(temp, TYP_I_IMPL);
        if (deferDispatch && (logicalPreparation != nullptr) && !isDelegate && !versioned && opts.OptimizationEnabled() &&
            !opts.IsOSR() && !compIsForInlining() && fgPredsComputed && compCurBB->HasFlag(BBF_BACKWARD_JUMP))
        {
            // Cache a multi-callable entry by receiver identity for this activation only.
            // A miss resolves at the original call site, after argument evaluation.
            const unsigned cachedReceiver = lvaGrabTemp(true DEBUGARG("SoA virtual cached receiver"));
            lvaGetDesc(cachedReceiver)->lvType = TYP_REF;
            if (!fgFirstBB->HasFlag(BBF_INTERNAL) || (fgFirstBB->bbPreds != nullptr) || fgFirstBB->hasTryIndex())
            {
                fgCreateNewInitBB();
                fgFirstBB->SetFlags(BBF_IMPORTED);
            }
            fgNewStmtAtBeg(fgFirstBB, gtNewStoreLclVarNode(temp, gtNewZeroConNode(TYP_I_IMPL)));
            fgNewStmtAtBeg(fgFirstBB, gtNewStoreLclVarNode(cachedReceiver, gtNewNull()));

            GenTree* differentReceiver =
                gtNewOperNode(GT_NE, TYP_INT, gtCloneExpr(receiver), gtNewLclvNode(cachedReceiver, TYP_REF));
            // Guard the initially empty cache against a null receiver.
            GenTree* empty =
                gtNewOperNode(GT_EQ, TYP_INT, gtNewLclvNode(temp, TYP_I_IMPL), gtNewZeroConNode(TYP_I_IMPL));
            GenTree* miss = gtNewOperNode(GT_OR, TYP_INT, differentReceiver, empty);
            GenTree* publish = gtNewOperNode(GT_COMMA, TYP_VOID, gtNewStoreLclVarNode(temp, lookup),
                                             gtNewStoreLclVarNode(cachedReceiver, gtCloneExpr(receiver)));
            GenTreeQmark* update =
                gtNewQmarkNode(TYP_VOID, miss, gtNewColonNode(TYP_VOID, publish, gtNewNothingNode()));
            update->SetEarlyExpandableQmark();
            optMethodFlags |= OMF_HAS_EARLY_QMARKS;
            *logicalPreparation = update;
        }
        else if (deferDispatch)
        {
            // Keep the lookup inside the selected arm without exposing the specialized
            // call to ordinary generic-virtual devirtualization.
            target = gtNewOperNode(GT_COMMA, TYP_I_IMPL, gtNewStoreLclVarNode(temp, lookup), target);
        }
        else
            impStoreToTemp(temp, lookup, CHECK_SPILL_ALL);
        call = gtNewIndCallNode(target, retType, impCurStmtDI);
    }
    else
    {
        if (receiver != nullptr && (bridge.nullInstanceCheck || isCallvirt))
            impAppendTree(gtNewNullCheck(gtCloneExpr(receiver)), CHECK_SPILL_ALL, impCurStmtDI);
        if (versioned)
        {
            GenTree* lookup = gtNewVirtualFunctionLookupHelperCallNode(
                CORINFO_HELP_VIRTUAL_FUNC_PTR, TYP_I_IMPL, gtNewNull(), gtNewIconEmbMethHndNode(bridge.hMethod),
                gtNewIconNode(CORINFO_SOA_REF_VERSIONED_DIRECT, TYP_I_IMPL));
            const unsigned target = lvaGrabTemp(true DEBUGARG("SoA versioned bridge target"));
            lvaGetDesc(target)->lvType = TYP_I_IMPL;
            GenTree* address = gtNewLclvNode(target, TYP_I_IMPL);
            if (deferDispatch)
                address = gtNewOperNode(GT_COMMA, TYP_I_IMPL, gtNewStoreLclVarNode(target, lookup), address);
            else
                impStoreToTemp(target, lookup, CHECK_SPILL_ALL);
            call = gtNewIndCallNode(address, retType, impCurStmtDI);
        }
        else
            call = gtNewCallNode(CT_USER_FUNC, bridge.hMethod, retType, impCurStmtDI);
    }
    if (hasReceiver)
        call->gtArgs.PushBack(this, NewCallArg::Primitive(receiver));
    else if (isDelegate)
    {
        GenTree* address = gtNewOperNode(GT_ADD, TYP_BYREF, receiver,
            gtNewIconNode(eeGetEEInfo()->offsetOfDelegateInstance, TYP_I_IMPL));
        call->gtArgs.PushBack(this, NewCallArg::Primitive(gtNewIndir(TYP_REF, address)));
    }
    const bool mixedArgs = (bridge.sig.flags & CORINFO_SIGFLAG_SOA_MIXED_ARGS) != 0;
    auto pushRow = [&](unsigned array, unsigned index, unsigned raw) {
        GenTree* arrayRef = array == BAD_VAR_NUM ? static_cast<GenTree*>(gtNewNull()) : gtNewLclvNode(array, TYP_REF);
        call->gtArgs.PushBack(this, NewCallArg::Primitive(arrayRef));
        call->gtArgs.PushBack(this, NewCallArg::Primitive(index == BAD_VAR_NUM ? gtNewZeroConNode(TYP_I_IMPL)
                                                                             : gtNewLclvNode(index, TYP_I_IMPL)));
        if (mixedArgs)
            call->gtArgs.PushBack(this, NewCallArg::Primitive(raw == BAD_VAR_NUM ? gtNewZeroConNode(TYP_BYREF)
                                                                               : gtNewLclvNode(raw, TYP_BYREF)));
    };
    pushRow(array, index, raw);
    if (second != nullptr)
        pushRow(second->array, second->index, second->raw);
    if (value != nullptr)
        call->gtArgs.PushBack(this, NewCallArg::Primitive(value));
    return call;
}

bool Compiler::impGetMixedSoaOrdinaryCall(const BYTE* call, const CORINFO_CALL_INFO& bridge,
                                         CORINFO_CALL_INFO* ordinary)
{
    // Both branches use the original call-site access rules. The ordinary branch
    // supports signatures without hidden arguments or a return buffer.
    const bool isVirtual = bridge.kind == CORINFO_VIRTUALCALL_LDVIRTFTN &&
                           ((bridge.methodFlags & CORINFO_FLG_SOA_ROW_REF_RECEIVER) != 0);
    const bool isDelegate = (bridge.methodFlags & CORINFO_FLG_SOA_ROW_REF_DELEGATE) != 0;
    if ((!isVirtual && !isDelegate &&
         (*call != CEE_CALL || (bridge.methodFlags & CORINFO_FLG_SOA_ROW_REF_RECEIVER) != 0)) ||
        ((bridge.sig.flags & CORINFO_SIGFLAG_SOA_SECOND_REF_ARG) != 0) ||
        varTypeIsStruct(JITtype2varType(bridge.sig.retType)))
        return false;

    CORINFO_RESOLVED_TOKEN token;
    impResolveToken(call + 1, &token, CORINFO_TOKENKIND_Method);
    const unsigned flags = CORINFO_CALLINFO_SECURITYCHECKS | ((isVirtual || isDelegate) ? CORINFO_CALLINFO_CALLVIRT : 0);
    eeGetCallInfo(&token, nullptr, static_cast<CORINFO_CALLINFO_FLAGS>(flags), ordinary);
    if (isVirtual)
    {
        if (ordinary->kind == CORINFO_CALL || ordinary->exactContextNeedsRuntimeLookup ||
            ordinary->thisTransform != CORINFO_NO_THIS_TRANSFORM || ordinary->hMethod != token.hMethod)
            return false;
        ordinary->contextHandle = MAKE_CLASSCONTEXT(token.hClass);
    }
    else if (ordinary->kind != CORINFO_CALL ||
             (isDelegate ? (ordinary->methodFlags & CORINFO_FLG_DELEGATE_INVOKE) == 0
                         : (ordinary->methodFlags & CORINFO_FLG_STATIC) == 0))
        return false;
    const unsigned valueCount = (bridge.sig.flags & CORINFO_SIGFLAG_SOA_VALUE_ARG) != 0 ? 1 : 0;
    const bool returnsRef = SoaBridgeReturnsRef(bridge);
    const bool compatible = (ordinary->accessAllowed == CORINFO_ACCESS_ALLOWED) &&
           !ordinary->exactContextNeedsRuntimeLookup &&
           ((ordinary->sig.callConv & ~CORINFO_CALLCONV_GENERIC) ==
            ((isVirtual || isDelegate) ? CORINFO_CALLCONV_HASTHIS : CORINFO_CALLCONV_DEFAULT)) &&
           (ordinary->sig.numArgs == 1 + valueCount) &&
           (returnsRef ? (ordinary->sig.retType == CORINFO_TYPE_BYREF)
                       : ((ordinary->sig.retType == bridge.sig.retType) &&
                          (ordinary->sig.retTypeClass == bridge.sig.retTypeClass)));
    if (compatible && (bridge.sig.callConv & CORINFO_CALLCONV_SOA_VALUE_FIRST) != 0)
        ordinary->sig.callConv = static_cast<CorInfoCallConv>(ordinary->sig.callConv | CORINFO_CALLCONV_SOA_VALUE_FIRST);
    return compatible;
}

GenTreeCall* Compiler::impBuildSoaOrdinaryCall(const CORINFO_CALL_INFO& ordinary, GenTree* receiver, unsigned raw,
                                               GenTree* value, var_types retType)
{
    GenTreeCall* call;
    if ((ordinary.methodFlags & CORINFO_FLG_DELEGATE_INVOKE) != 0)
    {
        assert(receiver != nullptr);
        call = gtNewCallNode(CT_USER_FUNC, ordinary.hMethod, retType, impCurStmtDI);
        call->gtCallMoreFlags |= GTF_CALL_M_DELEGATE_INV;
        call->gtArgs.PushBack(this, NewCallArg::Primitive(receiver).WellKnown(WellKnownArg::ThisPointer));
    }
    else if ((receiver != nullptr) && (ordinary.kind == CORINFO_VIRTUALCALL_VTABLE))
    {
        GenTreeCall* virtualCall = gtNewCallNode(CT_USER_FUNC, ordinary.hMethod, retType, impCurStmtDI);
        virtualCall->gtArgs.PushBack(this, NewCallArg::Primitive(receiver).WellKnown(WellKnownArg::ThisPointer));
        GenTree* target = fgExpandVirtualVtableCallTarget(virtualCall);
        call = gtNewIndCallNode(target, retType, impCurStmtDI);
        call->gtArgs.PushBack(this, NewCallArg::Primitive(receiver));
    }
    else if (receiver != nullptr)
    {
        CORINFO_CLASS_HANDLE declaringType = reinterpret_cast<CORINFO_CLASS_HANDLE>(
            reinterpret_cast<size_t>(ordinary.contextHandle) & ~CORINFO_CONTEXTFLAGS_MASK);
        GenTreeCall* lookup = gtNewVirtualFunctionLookupHelperCallNode(
            CORINFO_HELP_VIRTUAL_FUNC_PTR, TYP_I_IMPL, gtCloneExpr(receiver), gtNewIconEmbMethHndNode(ordinary.hMethod),
            gtNewIconEmbClsHndNode(declaringType));
        unsigned temp = lvaGrabTemp(true DEBUGARG("Mixed SoA ordinary virtual target"));
        lvaGetDesc(temp)->lvType = TYP_I_IMPL;
        GenTree* target = gtNewOperNode(GT_COMMA, TYP_I_IMPL, gtNewStoreLclVarNode(temp, lookup),
                                        gtNewLclvNode(temp, TYP_I_IMPL));
        call = gtNewIndCallNode(target, retType, impCurStmtDI);
        // The helper has already resolved the target. Pass the receiver as the first
        // physical argument of this indirect managed call.
        call->gtArgs.PushBack(this, NewCallArg::Primitive(receiver));
    }
    else
        call = gtNewCallNode(CT_USER_FUNC, ordinary.hMethod, retType, impCurStmtDI);
    const bool valueFirst = (ordinary.sig.callConv & CORINFO_CALLCONV_SOA_VALUE_FIRST) != 0;
    if (valueFirst)
        call->gtArgs.PushBack(this, NewCallArg::Primitive(value));
    call->gtArgs.PushBack(this, NewCallArg::Primitive(gtNewLclvNode(raw, TYP_BYREF)));
    if (!valueFirst && value != nullptr)
        call->gtArgs.PushBack(this, NewCallArg::Primitive(value));
    return call;
}

void Compiler::impRequireLogicalSoaRef(unsigned array)
{
    GenTree* isRaw = gtNewOperNode(GT_EQ, TYP_INT, gtNewLclvNode(array, TYP_REF), gtNewNull());
    GenTree* reject = gtNewMustThrowException(CORINFO_HELP_THROW_PLATFORM_NOT_SUPPORTED, TYP_VOID, nullptr);
    GenTreeQmark* check = gtNewQmarkNode(TYP_VOID, isRaw, gtNewColonNode(TYP_VOID, reject, gtNewNothingNode()));
    check->SetEarlyExpandableQmark();
    optMethodFlags |= OMF_HAS_EARLY_QMARKS;
    impAppendTree(check, CHECK_SPILL_ALL, impCurStmtDI);
}

SoaRefOperand Compiler::impFinishSoaRefCall(const CORINFO_CALL_INFO& bridge, GenTreeCall* call,
                                         CORINFO_CLASS_HANDLE element, unsigned sourceArray, unsigned sourceRaw,
                                         const CORINFO_CALL_INFO* ordinary, GenTree* ordinaryReceiver, GenTree* ordinaryValue,
                                         GenTreeCall* ordinaryEntry, GenTree* logicalPreparation)
{
    const unsigned resultIndex = lvaGrabTemp(true DEBUGARG("SoA ref bridge result index"));
    impStoreToTemp(resultIndex, gtNewZeroConNode(TYP_I_IMPL), CHECK_SPILL_ALL);
    call->gtArgs.PushBack(this, NewCallArg::Primitive(gtNewLclVarAddrNode(resultIndex, TYP_BYREF)));

    unsigned rawSlot = BAD_VAR_NUM;
    if ((bridge.sig.flags & CORINFO_SIGFLAG_SOA_MIXED_RESULT) != 0)
    {
        CORINFO_CLASS_HANDLE slotClass = info.compCompHnd->getBuiltinClass(CLASSID_BYREFERENCE);
        ClassLayout* layout = typGetObjLayout(slotClass);
        if ((layout->GetSize() != TARGET_POINTER_SIZE) || (layout->GetGCPtrType(0) != TYP_BYREF))
            BADCODE("Invalid mixed SoA ref result layout");

        rawSlot = lvaGrabTemp(true DEBUGARG("Mixed SoA ref result slot"));
        lvaSetStruct(rawSlot, slotClass, false);
        GenTree* address = gtNewLclVarAddrNode(rawSlot, TYP_BYREF);
        impAppendTree(gtNewStoreIndNode(TYP_BYREF, address, gtNewZeroConNode(TYP_BYREF), GTF_IND_TGT_NOT_HEAP),
                      CHECK_SPILL_ALL, impCurStmtDI);
        call->gtArgs.PushBack(this, NewCallArg::Primitive(gtNewLclVarAddrNode(rawSlot, TYP_BYREF)));
    }

    const unsigned resultArray = lvaGrabTemp(true DEBUGARG("SoA ref bridge result array"));
    unsigned resultRaw = BAD_VAR_NUM;
    if (ordinary != nullptr || ordinaryEntry != nullptr)
    {
        // Both entries write scratch results. A throwing call cannot change the caller's alias.
        impStoreToTemp(resultArray, gtNewNull(), CHECK_SPILL_ALL);
        GenTreeCall* ordinaryCall = ordinaryEntry != nullptr ? ordinaryEntry :
            impBuildSoaOrdinaryCall(*ordinary, ordinaryReceiver, sourceRaw, ordinaryValue, TYP_BYREF);
        GenTree* ordinaryStore;
        if (rawSlot != BAD_VAR_NUM)
        {
            GenTree* address = gtNewLclVarAddrNode(rawSlot, TYP_BYREF);
            ordinaryStore = gtNewStoreIndNode(TYP_BYREF, address, ordinaryCall, GTF_IND_TGT_NOT_HEAP);
        }
        else
        {
            resultRaw = lvaGrabTemp(true DEBUGARG("Mixed ref call ordinary result"));
            impStoreToTemp(resultRaw, gtNewZeroConNode(TYP_BYREF), CHECK_SPILL_ALL);
            ordinaryStore = gtNewStoreLclVarNode(resultRaw, ordinaryCall);
        }
        GenTree* isLogical = gtNewOperNode(GT_NE, TYP_INT, gtNewLclvNode(sourceArray, TYP_REF), gtNewNull());
        if ((ordinary != nullptr) && (ordinaryReceiver == nullptr) && (ordinaryEntry == nullptr))
        {
            isLogical->gtFlags |= GTF_RELOP_SOA_DISPATCH;
            optMethodFlags |= OMF_HAS_SOA_REF_DISPATCH;
        }
        GenTree* logicalStore = gtNewStoreLclVarNode(resultArray, call);
        if (logicalPreparation != nullptr)
        {
            logicalStore = gtNewOperNode(GT_COMMA, TYP_VOID, logicalPreparation, logicalStore);
        }
        GenTreeQmark* selected = gtNewQmarkNode(TYP_VOID, isLogical,
                                                gtNewColonNode(TYP_VOID, logicalStore, ordinaryStore));
        selected->SetEarlyExpandableQmark();
        optMethodFlags |= OMF_HAS_EARLY_QMARKS;
        impAppendTree(selected, CHECK_SPILL_ALL, impCurStmtDI);
    }
    else
    {
        impStoreToTemp(resultArray, call, CHECK_SPILL_ALL);
    }
    if (rawSlot != BAD_VAR_NUM)
    {
        resultRaw = lvaGrabTemp(true DEBUGARG("Mixed SoA ref result byref"));
        impStoreToTemp(resultRaw, gtNewLclFldNode(rawSlot, TYP_BYREF, 0), CHECK_SPILL_ALL);
    }
    return {element, resultArray, resultIndex, resultRaw};
}

void Compiler::impAccessSoaRefField(const CORINFO_FIELD_INFO& field, GenTree* object, const StackEntry* value)
{
    CORINFO_CLASS_HANDLE element = nullptr;
    if ((field.fieldAccessor != CORINFO_FIELD_INSTANCE) || (field.accessAllowed != CORINFO_ACCESS_ALLOWED) ||
        (field.structType == nullptr) ||
        (info.compCompHnd->getChildType(field.structType, &element) != CORINFO_TYPE_VALUECLASS) ||
        (object == nullptr) || !object->TypeIs(TYP_BYREF))
        BADCODE("Invalid SoA ref field access");

    impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("SoA ref field operands"));
    unsigned holder = lvaGrabTemp(true DEBUGARG("SoA ref field holder"));
    impStoreToTemp(holder, object, CHECK_SPILL_ALL);

    const SoaRefOperand* operand = value == nullptr ? nullptr : value->seTypeInfo.GetSoaRefOperand();
    unsigned ordinary = BAD_VAR_NUM;
    if (value != nullptr)
    {
        if (operand == nullptr)
        {
            if (!value->val->TypeIs(TYP_BYREF))
                BADCODE("Invalid value for SoA ref field");
            ordinary = lvaGrabTemp(true DEBUGARG("Ordinary SoA ref field value"));
            impStoreToTemp(ordinary, value->val, CHECK_SPILL_ALL);
        }
        else if (operand->elementClass != element)
            BADCODE("Incompatible SoA ref field assignment");
    }
    impAppendTree(gtNewNullCheck(gtNewLclvNode(holder, TYP_BYREF)), CHECK_SPILL_ALL, impCurStmtDI);

    auto address = [&](unsigned slot) {
        return gtNewOperNode(GT_ADD, TYP_BYREF, gtNewLclvNode(holder, TYP_BYREF),
                             gtNewIconNode(field.offset + slot * TARGET_POINTER_SIZE, TYP_I_IMPL));
    };
    if (value != nullptr)
    {
        GenTree* array = operand == nullptr || operand->array == BAD_VAR_NUM ? static_cast<GenTree*>(gtNewNull()) :
                                                                             gtNewLclvNode(operand->array, TYP_REF);
        const unsigned rawLocal = operand == nullptr ? ordinary : operand->raw;
        GenTree* raw = rawLocal == BAD_VAR_NUM ? gtNewZeroConNode(TYP_BYREF) : gtNewLclvNode(rawLocal, TYP_BYREF);
        GenTree* index = operand == nullptr || operand->index == BAD_VAR_NUM ? gtNewZeroConNode(TYP_I_IMPL) :
                                                                              gtNewLclvNode(operand->index, TYP_I_IMPL);
        const GenTreeFlags flags = GTF_IND_NONFAULTING | GTF_IND_TGT_NOT_HEAP;
        impAppendTree(gtNewStoreIndNode(TYP_REF, address(0), array, flags), CHECK_SPILL_ALL, impCurStmtDI);
        impAppendTree(gtNewStoreIndNode(TYP_BYREF, address(1), raw, flags), CHECK_SPILL_ALL, impCurStmtDI);
        impAppendTree(gtNewStoreIndNode(TYP_I_IMPL, address(2), index, flags), CHECK_SPILL_ALL, impCurStmtDI);
        return;
    }

    unsigned array = lvaGrabTemp(true DEBUGARG("SoA ref field array"));
    unsigned raw = lvaGrabTemp(true DEBUGARG("SoA ref field byref"));
    unsigned index = lvaGrabTemp(true DEBUGARG("SoA ref field index"));
    impStoreToTemp(array, gtNewIndir(TYP_REF, address(0), GTF_IND_NONFAULTING), CHECK_SPILL_ALL);
    impStoreToTemp(raw, gtNewIndir(TYP_BYREF, address(1), GTF_IND_NONFAULTING), CHECK_SPILL_ALL);
    impStoreToTemp(index, gtNewIndir(TYP_I_IMPL, address(2), GTF_IND_NONFAULTING), CHECK_SPILL_ALL);
    auto* result = new (this, CMK_ImpStack) SoaRefOperand{element, array, index, raw};
    impPushOnStack(gtNewMustThrowException(CORINFO_HELP_THROW_PLATFORM_NOT_SUPPORTED, TYP_BYREF, nullptr),
                   typeInfo(result));
}

unsigned Compiler::impDecodeSoaArguments(CORINFO_SIG_INFO* sig, SoaArgumentSlot* slots)
{
    auto* args = new (this, CMK_ImpStack) CORINFO_ARG_LIST_HANDLE[sig->numArgs];
    CORINFO_ARG_LIST_HANDLE arg = sig->args;
    for (unsigned i = 0; i < sig->numArgs; i++)
    {
        args[i] = arg;
        arg = info.compCompHnd->getArgNext(arg);
    }

    unsigned logicalCount = 0;
    for (unsigned slot = 0; slot < sig->numArgs;)
    {
        CORINFO_CLASS_HANDLE element = nullptr;
        // Only the third slot of an expanded argument is a byref to an eligible row type.
        if (slot + 2 < sig->numArgs &&
            strip(info.compCompHnd->getArgType(sig, args[slot + 2], nullptr)) == CORINFO_TYPE_BYREF)
        {
            CORINFO_CLASS_HANDLE byref = info.compCompHnd->getArgClass(sig, args[slot + 2]);
            CORINFO_CLASS_HANDLE referent = nullptr;
            if (info.compCompHnd->getChildType(byref, &referent) == CORINFO_TYPE_VALUECLASS &&
                (info.compCompHnd->getClassAttribs(referent) & CORINFO_FLG_SOA_PROTOTYPE) != 0)
                element = referent;
        }
        const bool row = element != nullptr;
        if (row)
        {
            CORINFO_CLASS_HANDLE array = info.compCompHnd->getArgClass(sig, args[slot]);
            CORINFO_CLASS_HANDLE arrayElement = nullptr;
            if (array == nullptr ||
                info.compCompHnd->getChildType(array, &arrayElement) != CORINFO_TYPE_VALUECLASS ||
                arrayElement != element ||
                strip(info.compCompHnd->getArgType(sig, args[slot + 1], nullptr)) != CORINFO_TYPE_NATIVEINT)
                BADCODE("Invalid SoA bridge argument list");
        }
        CORINFO_CLASS_HANDLE structClass = nullptr;
        var_types ordinaryType = TYP_UNDEF;
        if (!row)
        {
            ordinaryType = JITtype2varType(strip(info.compCompHnd->getArgType(sig, args[slot], &structClass)));
        }
        slots[logicalCount++] = {slot, element, structClass, ordinaryType};
        slot += row ? 3 : 1;
    }
    return logicalCount;
}

void Compiler::impPushSoaCallArguments(GenTreeCall* call, const SoaArgumentSlot* slots, unsigned count)
{
    for (unsigned i = count; i > 0; i--)
    {
        const StackEntry entry = impPopStack();
        const SoaArgumentSlot& slot = slots[i - 1];
        if (slot.element == nullptr)
        {
            if (varTypeIsStruct(slot.ordinaryType))
            {
                GenTree* value = impNormStructVal(entry.val, CHECK_SPILL_ALL);
                call->gtArgs.PushFront(this, NewCallArg::Struct(value, value->TypeGet(),
                                                             typGetObjLayout(slot.structClass)));
            }
            else
            {
                GenTree* value = impImplicitR4orR8Cast(entry.val, slot.ordinaryType);
                value = impImplicitIorI4Cast(value, slot.ordinaryType);
                call->gtArgs.PushFront(this, NewCallArg::Primitive(value, slot.ordinaryType));
            }
            continue;
        }
        const SoaRefOperand* row = entry.seTypeInfo.GetSoaRefOperand();
        GenTree* raw = row == nullptr ? entry.val :
                       row->raw == BAD_VAR_NUM ? gtNewZeroConNode(TYP_BYREF) : gtNewLclvNode(row->raw, TYP_BYREF);
        GenTree* index = row == nullptr || row->index == BAD_VAR_NUM ? gtNewZeroConNode(TYP_I_IMPL) :
                                                                     gtNewLclvNode(row->index, TYP_I_IMPL);
        GenTree* array = row == nullptr || row->array == BAD_VAR_NUM ? static_cast<GenTree*>(gtNewNull()) :
                                                                    gtNewLclvNode(row->array, TYP_REF);
        call->gtArgs.PushFront(this, NewCallArg::Primitive(raw));
        call->gtArgs.PushFront(this, NewCallArg::Primitive(index));
        call->gtArgs.PushFront(this, NewCallArg::Primitive(array));
    }
}

bool Compiler::impConsumeSoaArgumentList(const BYTE* callCode, const BYTE* end, bool arrayGetter,
                                         CORINFO_RESOLVED_TOKEN* constraint)
{
    if ((!arrayGetter && (optMethodFlags & OMF_HAS_SOA_STACK_REF) == 0) ||
        (end - callCode < 1 + sizeof(mdToken)) ||
        ((*callCode != CEE_CALL) && (*callCode != CEE_CALLVIRT)) || (!arrayGetter && impStackHeight() == 0))
        return false;

    bool hasRow = false;
    for (unsigned i = 0; i < impStackHeight(); i++)
        hasRow |= impStackTop(i).seTypeInfo.GetSoaRefOperand() != nullptr;
    if (!arrayGetter && !hasRow)
        return false;

    CORINFO_RESOLVED_TOKEN token;
    impResolveToken(callCode + 1, &token, CORINFO_TOKENKIND_Method);
    if (constraint == nullptr &&
        (info.compCompHnd->getMethodAttribs(token.hMethod) & CORINFO_FLG_SOA_ROW_REF_ENTRY) == 0)
        return false;
    // Reflection checks the returned byref for null and then boxes its value.
    // The generated invocation stub passes ordinary byrefs to boxed arguments.
    bool boxesRefResult = false;
    const BYTE* next = callCode + 1 + sizeof(mdToken);
    const BYTE* methodEnd = info.compCode + info.compILCodeSize;
    if (arrayGetter && methodEnd - next >= 3 && next[0] == CEE_DUP && next[1] == CEE_BRTRUE_S && next[2] < 128)
    {
        const unsigned distance = next[2];
        if (static_cast<size_t>(methodEnd - (next + 3)) >= distance + 1 + sizeof(mdToken) + 1)
        {
            const BYTE* target = next + 3 + distance;
            boxesRefResult = target[0] == CEE_LDOBJ && target[1 + sizeof(mdToken)] == CEE_BOX;
        }
    }
    CORINFO_CALL_INFO bridge;
    const unsigned flags = CORINFO_CALLINFO_SECURITYCHECKS | CORINFO_CALLINFO_SOA_ROW_REF |
                           (boxesRefResult ? CORINFO_CALLINFO_SOA_ARGUMENT_LIST : 0) |
                           (*callCode == CEE_CALLVIRT ? CORINFO_CALLINFO_CALLVIRT : 0);
    eeGetCallInfo(&token, constraint, static_cast<CORINFO_CALLINFO_FLAGS>(flags), &bridge);
    if ((bridge.sig.callConv & CORINFO_CALLCONV_SOA_ARG_LIST) == 0 ||
        (bridge.kind != CORINFO_CALL && bridge.kind != CORINFO_VIRTUALCALL_LDVIRTFTN) ||
        bridge.accessAllowed != CORINFO_ACCESS_ALLOWED)
        return false;

    auto* slots = new (this, CMK_ImpStack) SoaArgumentSlot[bridge.sig.numArgs];
    const bool returnsRef = SoaBridgeReturnsRef(bridge);
    if (arrayGetter && !returnsRef)
        return false;
    const bool hasReceiver = (bridge.methodFlags & CORINFO_FLG_SOA_ROW_REF_RECEIVER) != 0;
    const bool isDelegate = (bridge.methodFlags & CORINFO_FLG_SOA_ROW_REF_DELEGATE) != 0;
    const bool needsReceiver = hasReceiver || isDelegate;
    CORINFO_SIG_INFO inputSig = bridge.sig;
    if (returnsRef)
        inputSig.numArgs -= 2;
    if (hasReceiver)
    {
        inputSig.args = info.compCompHnd->getArgNext(inputSig.args);
        inputSig.numArgs--;
    }
    const unsigned count = impDecodeSoaArguments(&inputSig, slots);
    if (impStackHeight() < count + needsReceiver || (needsReceiver && !impStackTop(count).val->TypeIs(TYP_REF)))
        return false;

    bool hasLogicalArgument = false;
    for (unsigned i = 0; i < count; i++)
    {
        const StackEntry& entry = impStackTop(count - 1 - i);
        const SoaRefOperand* operand = entry.seTypeInfo.GetSoaRefOperand();
        if (arrayGetter && !boxesRefResult && slots[i].element != nullptr)
            return false;
        if (operand != nullptr)
        {
            if (operand->elementClass != slots[i].element)
                return false;
            hasLogicalArgument = true;
        }
        else if (entry.val->TypeIs(TYP_BYREF) != (slots[i].element != nullptr || slots[i].ordinaryType == TYP_BYREF))
            return false;
    }
    if (!hasLogicalArgument && !arrayGetter)
        return false;

    impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("SoA bridge argument list"));
    const var_types retType = JITtype2varType(bridge.sig.retType);
    const bool versioned = (bridge.methodFlags & CORINFO_FLG_SOA_ROW_REF_VERSIONED) != 0;
    GenTree* receiver = nullptr;
    GenTreeCall* call;
    if (needsReceiver)
    {
        const unsigned temp = lvaGrabTemp(true DEBUGARG("SoA argument list receiver"));
        impStoreToTemp(temp, impStackTop(count).val, CHECK_SPILL_NONE);
        receiver = gtNewLclvNode(temp, TYP_REF);
    }
    if (bridge.kind == CORINFO_VIRTUALCALL_LDVIRTFTN)
    {
        assert(receiver != nullptr);
        CORINFO_CLASS_HANDLE declaringType = reinterpret_cast<CORINFO_CLASS_HANDLE>(
            reinterpret_cast<size_t>(bridge.contextHandle) & ~CORINFO_CONTEXTFLAGS_MASK);
        GenTree* lookupType = isDelegate ? gtNewIconNode(CORINFO_SOA_REF_UNCACHED_DELEGATE, TYP_I_IMPL)
                                        : gtNewIconEmbClsHndNode(declaringType);
        if (versioned && !isDelegate)
            lookupType = gtNewOperNode(GT_OR, TYP_I_IMPL, lookupType,
                                       gtNewIconNode(CORINFO_SOA_REF_VERSIONED_VIRTUAL_TAG, TYP_I_IMPL));
        GenTreeCall* lookup = gtNewVirtualFunctionLookupHelperCallNode(
            CORINFO_HELP_VIRTUAL_FUNC_PTR, TYP_I_IMPL, gtCloneExpr(receiver),
            gtNewIconEmbMethHndNode(bridge.hMethod), lookupType);
        const unsigned target = lvaGrabTemp(true DEBUGARG("SoA argument list target"));
        impStoreToTemp(target, lookup, CHECK_SPILL_NONE);
        call = gtNewIndCallNode(gtNewLclvNode(target, TYP_I_IMPL), retType, impCurStmtDI);
    }
    else
    {
        if (receiver != nullptr && (bridge.nullInstanceCheck || *callCode == CEE_CALLVIRT))
            impAppendTree(gtNewNullCheck(gtCloneExpr(receiver)), CHECK_SPILL_NONE, impCurStmtDI);
        if (versioned)
        {
            GenTree* lookup = gtNewVirtualFunctionLookupHelperCallNode(
                CORINFO_HELP_VIRTUAL_FUNC_PTR, TYP_I_IMPL, gtNewNull(), gtNewIconEmbMethHndNode(bridge.hMethod),
                gtNewIconNode(CORINFO_SOA_REF_VERSIONED_DIRECT, TYP_I_IMPL));
            const unsigned target = lvaGrabTemp(true DEBUGARG("SoA versioned argument list target"));
            impStoreToTemp(target, lookup, CHECK_SPILL_NONE);
            call = gtNewIndCallNode(gtNewLclvNode(target, TYP_I_IMPL), retType, impCurStmtDI);
        }
        else
            call = gtNewCallNode(CT_USER_FUNC, bridge.hMethod, retType, impCurStmtDI);
    }
    impPushSoaCallArguments(call, slots, count);
    if (needsReceiver)
    {
        impPopStack(1);
        GenTree* targetReceiver = receiver;
        if (isDelegate)
        {
            GenTree* address = gtNewOperNode(GT_ADD, TYP_BYREF, receiver,
                gtNewIconNode(eeGetEEInfo()->offsetOfDelegateInstance, TYP_I_IMPL));
            targetReceiver = gtNewIndir(TYP_REF, address);
        }
        call->gtArgs.PushFront(this, NewCallArg::Primitive(targetReceiver));
    }
    if (returnsRef)
    {
        CORINFO_CLASS_HANDLE element = nullptr;
        if (info.compCompHnd->getChildType(bridge.sig.retTypeClass, &element) != CORINFO_TYPE_VALUECLASS)
            BADCODE("Invalid SoA bridge result type");
        auto* result = new (this, CMK_ImpStack) SoaRefOperand(impFinishSoaRefCall(
            bridge, call, element, BAD_VAR_NUM, BAD_VAR_NUM, nullptr, nullptr, nullptr));
        impPushOnStack(gtNewMustThrowException(CORINFO_HELP_THROW_PLATFORM_NOT_SUPPORTED, TYP_BYREF, nullptr),
                       typeInfo(result));
    }
    else if (retType == TYP_VOID)
        impAppendTree(call, CHECK_SPILL_ALL, impCurStmtDI);
    else
        impPushOnStack(impFixupCallStructReturn(call, bridge.sig.retTypeClass),
                       makeTypeInfo(bridge.sig.retType, bridge.sig.retTypeClass));
    return true;
}

bool Compiler::impDecodeSoaSourceArguments(CORINFO_SIG_INFO* sig, SoaArgumentSlot* slots, unsigned stackSkip,
                                           bool allowNoRow)
{
    const unsigned count = sig->numArgs;
    if (impStackHeight() < count + stackSkip || sig->hasThis() || sig->getCallConv() != CORINFO_CALLCONV_DEFAULT)
        return false;

    CORINFO_ARG_LIST_HANDLE arg = sig->args;
    bool hasRow = false;
    for (unsigned i = 0; i < count; i++, arg = info.compCompHnd->getArgNext(arg))
    {
        CORINFO_CLASS_HANDLE structClass = nullptr;
        CORINFO_CLASS_HANDLE element = nullptr;
        const var_types type = JITtype2varType(strip(info.compCompHnd->getArgType(sig, arg, &structClass)));
        if (type == TYP_BYREF)
        {
            CORINFO_CLASS_HANDLE byref = info.compCompHnd->getArgClass(sig, arg);
            if (byref == nullptr || info.compCompHnd->getChildType(byref, &element) != CORINFO_TYPE_VALUECLASS ||
                (info.compCompHnd->getClassAttribs(element) & CORINFO_FLG_SOA_PROTOTYPE) == 0)
                element = nullptr;
        }
        const StackEntry& entry = impStackTop(count - 1 - i + stackSkip);
        if (const SoaRefOperand* row = entry.seTypeInfo.GetSoaRefOperand())
        {
            if (row->elementClass != element)
                return false;
            hasRow = true;
        }
        else if (entry.val->TypeIs(TYP_BYREF) != (type == TYP_BYREF))
            return false;
        slots[i] = {i, element, structClass, type};
    }
    return hasRow || allowNoRow;
}

CORINFO_CLASS_HANDLE Compiler::impSoaResultElement(const CORINFO_SIG_INFO& sig)
{
    CORINFO_CLASS_HANDLE element = nullptr;
    if (sig.retType == CORINFO_TYPE_BYREF && sig.retTypeSigClass != nullptr &&
        info.compCompHnd->getChildType(sig.retTypeSigClass, &element) == CORINFO_TYPE_VALUECLASS &&
        (info.compCompHnd->getClassAttribs(element) & CORINFO_FLG_SOA_PROTOTYPE) != 0)
        return element;
    return nullptr;
}

void Compiler::impEmitResolvedSoaList(const CORINFO_SIG_INFO& sig, const SoaArgumentSlot* slots,
                                      GenTree* method, unsigned lookupKind)
{
    GenTreeCall* lookup = gtNewVirtualFunctionLookupHelperCallNode(
        CORINFO_HELP_VIRTUAL_FUNC_PTR, TYP_I_IMPL, gtNewNull(), method,
        gtNewIconNode(lookupKind, TYP_I_IMPL));
    const unsigned target = lvaGrabTemp(true DEBUGARG("Resolved SoA argument list target"));
    impStoreToTemp(target, lookup, CHECK_SPILL_ALL);
    CORINFO_CLASS_HANDLE resultElement = impSoaResultElement(sig);
    const bool returnsRow = resultElement != nullptr;
    const var_types result = returnsRow ? TYP_REF : JITtype2varType(sig.retType);
    GenTreeCall* call = gtNewIndCallNode(gtNewLclvNode(target, TYP_I_IMPL), result, impCurStmtDI);
    impPushSoaCallArguments(call, slots, sig.numArgs);
    if (returnsRow)
    {
        CORINFO_CALL_INFO bridge{};
        bridge.sig.flags = CORINFO_SIGFLAG_SOA_REF_RESULT | CORINFO_SIGFLAG_SOA_MIXED_RESULT;
        auto* row = new (this, CMK_ImpStack) SoaRefOperand(impFinishSoaRefCall(
            bridge, call, resultElement, BAD_VAR_NUM, BAD_VAR_NUM, nullptr, nullptr, nullptr));
        impPushOnStack(gtNewMustThrowException(CORINFO_HELP_THROW_PLATFORM_NOT_SUPPORTED, TYP_BYREF, nullptr),
                       typeInfo(row));
    }
    else if (result == TYP_VOID)
        impAppendTree(call, CHECK_SPILL_ALL, impCurStmtDI);
    else
        impPushOnStack(impFixupCallStructReturn(call, sig.retTypeClass), makeTypeInfo(sig.retType, sig.retTypeClass));
}

bool Compiler::impConsumeSharedSoaArgumentList(const CORINFO_CALL_INFO& ordinary, CORINFO_RESOLVED_TOKEN* token)
{
    CORINFO_SIG_INFO sig = ordinary.sig;
    auto* slots = new (this, CMK_ImpStack) SoaArgumentSlot[sig.numArgs];
    if (!impDecodeSoaSourceArguments(&sig, slots, 0))
        return false;
    bool runtimeLookup;
    GenTree* method = impTokenToHandle(token, &runtimeLookup);
    if (!runtimeLookup || method == nullptr)
        return false;
    impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("Shared SoA argument list"));
    impEmitResolvedSoaList(sig, slots, method, CORINFO_SOA_REF_SHARED_METHOD);
    return true;
}

bool Compiler::impConsumeSoaCalli(mdToken token)
{
    if (compIsForInlining() || impStackHeight() == 0 ||
        !impStackTop().val->TypeIs(TYP_I_IMPL))
        return false;

    CORINFO_SIG_INFO sig;
    eeGetSig(token, info.compScopeHnd, impTokenLookupContextHandle, &sig);
    const bool returnsRow = impSoaResultElement(sig) != nullptr;
    if (!returnsRow && (optMethodFlags & OMF_HAS_SOA_STACK_REF) == 0)
        return false;
    auto* slots = new (this, CMK_ImpStack) SoaArgumentSlot[sig.numArgs];
    if (!impDecodeSoaSourceArguments(&sig, slots, 1, returnsRow))
        return false;

    impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("Managed SoA indirect call operands"));
    GenTree* address = impPopStack().val;
    impEmitResolvedSoaList(sig, slots, address, CORINFO_SOA_REF_MANAGED_CALLI);
    return true;
}

bool Compiler::impConsumeSharedSoaRefCall(const BYTE* callCode, const BYTE* end)
{
    if (compIsForInlining() || impStackHeight() == 0 ||
        (end - callCode < 1 + sizeof(mdToken)) || *callCode != CEE_CALL)
        return false;
    if ((optMethodFlags & OMF_HAS_SOA_STACK_REF) == 0)
        return false;

    CORINFO_RESOLVED_TOKEN token;
    impResolveToken(callCode + 1, &token, CORINFO_TOKENKIND_Method);
    CORINFO_CALL_INFO ordinary;
    eeGetCallInfo(&token, nullptr, CORINFO_CALLINFO_SECURITYCHECKS, &ordinary);
    if ((ordinary.kind != CORINFO_CALL && ordinary.kind != CORINFO_CALL_CODE_POINTER) ||
        ordinary.accessAllowed != CORINFO_ACCESS_ALLOWED || !ordinary.exactContextNeedsRuntimeLookup ||
        (ordinary.methodFlags & CORINFO_FLG_STATIC) == 0)
        return false;
    if (ordinary.sig.numArgs > 2)
        return impConsumeSharedSoaArgumentList(ordinary, &token);

    const unsigned count = ordinary.sig.numArgs;
    if (count == 0 || impStackHeight() < count || varTypeIsStruct(JITtype2varType(ordinary.sig.retType)))
        return false;
    CORINFO_ARG_LIST_HANDLE rowArg = ordinary.sig.args;
    unsigned rowOffset = 0;
    var_types valueType = TYP_UNDEF;
    if (count == 2)
    {
        CORINFO_ARG_LIST_HANDLE second = info.compCompHnd->getArgNext(rowArg);
        CORINFO_ARG_LIST_HANDLE valueArg;
        const CorInfoType firstType = strip(info.compCompHnd->getArgType(&ordinary.sig, rowArg, nullptr));
        const CorInfoType secondType = strip(info.compCompHnd->getArgType(&ordinary.sig, second, nullptr));
        const bool firstByref = firstType == CORINFO_TYPE_BYREF;
        if ((firstByref && (secondType == CORINFO_TYPE_BYREF || secondType == CORINFO_TYPE_VALUECLASS)) ||
            (firstType == CORINFO_TYPE_VALUECLASS && secondType == CORINFO_TYPE_BYREF))
            return impConsumeSharedSoaArgumentList(ordinary, &token);
        if (firstByref)
        {
            rowOffset = 1;
            valueArg = second;
        }
        else
        {
            valueArg = rowArg;
            rowArg = second;
        }
        const CorInfoType declaredType = strip(info.compCompHnd->getArgType(&ordinary.sig, valueArg, nullptr));
        if (!((declaredType >= CORINFO_TYPE_BOOL && declaredType <= CORINFO_TYPE_DOUBLE) ||
              declaredType == CORINFO_TYPE_CLASS))
            return false;
        if (impStackTop(1 - rowOffset).seTypeInfo.GetSoaRefOperand() != nullptr)
            return false;
        valueType = JITtype2varType(declaredType);
    }
    const SoaRefOperand* row = impStackTop(rowOffset).seTypeInfo.GetSoaRefOperand();
    if (row == nullptr)
        return false;
    CORINFO_CLASS_HANDLE arg = info.compCompHnd->getArgClass(&ordinary.sig, rowArg);
    CORINFO_CLASS_HANDLE element = nullptr;
    if (arg == nullptr || info.compCompHnd->getChildType(arg, &element) != CORINFO_TYPE_VALUECLASS ||
        element != row->elementClass)
        return false;
    const bool returnsRef = ordinary.sig.retType == CORINFO_TYPE_BYREF;
    if (returnsRef && ordinary.sig.retTypeSigClass != arg)
        return impConsumeSharedSoaArgumentList(ordinary, &token);
    bool runtimeLookup;
    GenTree* method = impTokenToHandle(&token, &runtimeLookup);
    if (!runtimeLookup || method == nullptr)
        return false;

    impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("SoA shared call operands"));
    unsigned valueTemp = BAD_VAR_NUM;
    if (count == 2)
    {
        GenTree* value = impImplicitR4orR8Cast(impStackTop(1 - rowOffset).val, valueType);
        value = impImplicitIorI4Cast(value, valueType);
        valueTemp = lvaGrabTemp(true DEBUGARG("Ordinary shared SoA argument"));
        impStoreToTemp(valueTemp, value, CHECK_SPILL_ALL);
    }
    impPopStack(count);
    const bool mixed = row->raw != BAD_VAR_NUM;
    GenTree* ordinaryMethod = nullptr;
    if (mixed)
    {
        const unsigned methodTemp = lvaGrabTemp(true DEBUGARG("Exact shared SoA target"));
        impStoreToTemp(methodTemp, method, CHECK_SPILL_ALL);
        method = gtNewLclvNode(methodTemp, TYP_I_IMPL);
        ordinaryMethod = gtNewLclvNode(methodTemp, TYP_I_IMPL);
    }
    auto loadTarget = [&](GenTree* receiver, GenTree* descriptor, unsigned kind, bool defer) -> GenTree* {
        GenTreeCall* lookup = gtNewVirtualFunctionLookupHelperCallNode(
            CORINFO_HELP_VIRTUAL_FUNC_PTR, TYP_I_IMPL, receiver, descriptor, gtNewIconNode(kind, TYP_I_IMPL));
        const unsigned temp = lvaGrabTemp(true DEBUGARG("Shared SoA call target"));
        if (!defer)
        {
            impStoreToTemp(temp, lookup, CHECK_SPILL_ALL);
            return gtNewLclvNode(temp, TYP_I_IMPL);
        }
        lvaGetDesc(temp)->lvType = TYP_I_IMPL;
        return gtNewOperNode(GT_COMMA, TYP_I_IMPL, gtNewStoreLclVarNode(temp, lookup), gtNewLclvNode(temp, TYP_I_IMPL));
    };
    const var_types type = returnsRef ? TYP_REF : JITtype2varType(ordinary.sig.retType);
    const unsigned lookupKind = (ordinary.methodFlags & CORINFO_FLG_SOA_ROW_REF_VERSIONED) != 0
        ? CORINFO_SOA_REF_VERSIONED_SHARED : CORINFO_SOA_REF_SHARED_METHOD;
    GenTree* target = loadTarget(gtNewLclvNode(row->array, TYP_REF), method, lookupKind, mixed);
    GenTreeCall* call = gtNewIndCallNode(target, type, impCurStmtDI);
    call->gtArgs.PushBack(this, NewCallArg::Primitive(gtNewLclvNode(row->array, TYP_REF)));
    call->gtArgs.PushBack(this, NewCallArg::Primitive(gtNewLclvNode(row->index, TYP_I_IMPL)));
    auto pushValue = [&](GenTreeCall* entry) {
        if (valueTemp != BAD_VAR_NUM)
        {
            GenTree* value = gtNewLclvNode(valueTemp, lvaGetDesc(valueTemp)->TypeGet());
            entry->gtArgs.PushBack(this, NewCallArg::Primitive(value, valueType));
        }
    };
    pushValue(call);
    GenTreeCall* ordinaryEntry = nullptr;
    if (mixed)
    {
        GenTree* rawTarget = loadTarget(gtNewNull(), ordinaryMethod, CORINFO_SOA_REF_SHARED_ORDINARY_METHOD, true);
        ordinaryEntry = gtNewIndCallNode(rawTarget, returnsRef ? TYP_BYREF : type, impCurStmtDI);
        if (rowOffset == 0)
            pushValue(ordinaryEntry);
        ordinaryEntry->gtArgs.PushBack(this, NewCallArg::Primitive(gtNewLclvNode(row->raw, TYP_BYREF)));
        if (rowOffset != 0)
            pushValue(ordinaryEntry);
    }
    if (returnsRef)
    {
        // The exact runtime entry can return either row representation.
        CORINFO_CALL_INFO bridge{};
        bridge.sig.flags = CORINFO_SIGFLAG_SOA_REF_RESULT | CORINFO_SIGFLAG_SOA_MIXED_RESULT;
        auto* result = new (this, CMK_ImpStack) SoaRefOperand(impFinishSoaRefCall(
            bridge, call, element, row->array, row->raw, nullptr, nullptr, nullptr, ordinaryEntry));
        impPushOnStack(gtNewMustThrowException(CORINFO_HELP_THROW_PLATFORM_NOT_SUPPORTED, TYP_BYREF, nullptr),
                       typeInfo(result));
    }
    else
    {
        GenTree* result = call;
        if (mixed)
        {
            GenTree* isLogical = gtNewOperNode(GT_NE, TYP_INT, gtNewLclvNode(row->array, TYP_REF), gtNewNull());
            GenTreeQmark* selected = gtNewQmarkNode(type, isLogical, gtNewColonNode(type, call, ordinaryEntry));
            selected->SetEarlyExpandableQmark();
            optMethodFlags |= OMF_HAS_EARLY_QMARKS;
            result = selected;
        }
        if (type == TYP_VOID)
            impAppendTree(result, CHECK_SPILL_ALL, impCurStmtDI);
        else
            impPushOnStack(result, makeTypeInfo(ordinary.sig.retType, ordinary.sig.retTypeClass));
    }
    return true;
}

// Materialize a span from a logical row reference. Raw references follow the normal managed constructors.
bool Compiler::impImportSoaSpan(CORINFO_CLASS_HANDLE spanClass, CORINFO_SIG_INFO& signature)
{
    const unsigned numArgs = signature.numArgs;
    if ((numArgs != 1 && numArgs != 2) || impStackHeight() < numArgs ||
        impStackTop(numArgs - 1).seTypeInfo.GetSoaRefOperand() == nullptr ||
        strip(info.compCompHnd->getArgType(&signature, signature.args, nullptr)) != CORINFO_TYPE_BYREF ||
        !isSpanClass(spanClass) || info.compCompHnd->getClassNumInstanceFields(spanClass) != 3)
    {
        return false;
    }

    impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("Create span from SoA row"));
    GenTree* length = numArgs == 2 ? impPopStack().val : gtNewIconNode(1);
    const SoaRefOperand* row = impPopStack().seTypeInfo.GetSoaRefOperand();

    unsigned span = lvaGrabTemp(true DEBUGARG("span from SoA row"));
    lvaSetStruct(span, spanClass, false);
    GenTree* array = gtNewLclvNode(row->array, TYP_REF);
    GenTree* reference = gtNewOperNode(GT_ADD, TYP_BYREF, array, gtNewIconNode(SIZEOF__CORINFO_Object, TYP_I_IMPL));
    GenTree* start = gtNewCastNode(TYP_INT, gtNewLclvNode(row->index, TYP_I_IMPL), false, TYP_INT);
    start = gtNewOperNode(GT_ADD, TYP_INT, start, gtNewIconNode(1));
    if (row->raw != BAD_VAR_NUM)
    {
        GenTree* isLogical = gtNewOperNode(GT_NE, TYP_INT, gtNewLclvNode(row->array, TYP_REF), gtNewNull());
        GenTree* raw = gtNewLclvNode(row->raw, TYP_BYREF);
        GenTreeQmark* selectReference = gtNewQmarkNode(TYP_BYREF, isLogical, gtNewColonNode(TYP_BYREF, reference, raw));
        GenTreeQmark* selectStart =
            gtNewQmarkNode(TYP_INT, gtCloneExpr(isLogical), gtNewColonNode(TYP_INT, start, gtNewIconNode(0)));
        selectReference->SetEarlyExpandableQmark();
        selectStart->SetEarlyExpandableQmark();
        optMethodFlags |= OMF_HAS_EARLY_QMARKS;
        reference = selectReference;
        start = selectStart;
    }

    impAppendTree(gtNewStoreLclFldNode(span, TYP_BYREF, getSpanFieldOffset(spanClass, 0), reference),
                  CHECK_SPILL_ALL, impCurStmtDI);
    impAppendTree(gtNewStoreLclFldNode(span, TYP_INT, getSpanFieldOffset(spanClass, 1), length),
                  CHECK_SPILL_ALL, impCurStmtDI);
    impAppendTree(gtNewStoreLclFldNode(span, TYP_INT, getSpanFieldOffset(spanClass, 2), start),
                  CHECK_SPILL_ALL, impCurStmtDI);
    impPushOnStack(impCreateLocalNode(span DEBUGARG(0)), makeTypeInfo(CORINFO_TYPE_VALUECLASS, spanClass));
    return true;
}

bool Compiler::impConsumeSoaRefIdentity(const BYTE* call, const BYTE* end)
{
    if (end - call < 1 + sizeof(mdToken) || *call != CEE_CALL)
        return false;

    CORINFO_RESOLVED_TOKEN token;
    impResolveToken(call + 1, &token, CORINFO_TOKENKIND_Method);
    if ((info.compCompHnd->getMethodAttribs(token.hMethod) & CORINFO_FLG_INTRINSIC) == 0)
        return false;
    const NamedIntrinsic intrinsic = lookupNamedIntrinsic(token.hMethod);
    if (impStackHeight() >= 2 && impStackTop(1).seTypeInfo.GetSoaRefOperand() != nullptr)
    {
        const char* className = nullptr;
        const char* namespaceName = nullptr;
        const char* name = info.compCompHnd->getMethodNameFromMetadata(token.hMethod, &className, &namespaceName, nullptr, 0);
        if (className != nullptr && namespaceName != nullptr && strcmp(className, "MemoryMarshal") == 0 &&
            strcmp(namespaceName, "System.Runtime.InteropServices") == 0 &&
            (strcmp(name, "CreateSpan") == 0 || strcmp(name, "CreateReadOnlySpan") == 0))
        {
            CORINFO_SIG_INFO sig;
            info.compCompHnd->getMethodSig(token.hMethod, &sig);
            return impImportSoaSpan(sig.retTypeClass, sig);
        }
    }
    if (intrinsic == NI_SRCS_UNSAFE_AsRef)
    {
        if (impStackHeight() == 0 || impStackTop().seTypeInfo.GetSoaRefOperand() == nullptr)
            return false;
        CORINFO_SIG_INFO sig;
        info.compCompHnd->getMethodSig(token.hMethod, &sig);
        return sig.numArgs == 1 && strip(info.compCompHnd->getArgType(&sig, sig.args, nullptr)) == CORINFO_TYPE_BYREF;
    }
    if (intrinsic != NI_SRCS_UNSAFE_AreSame && intrinsic != NI_SRCS_UNSAFE_IsNullRef)
        return false;

    const bool isNull = intrinsic == NI_SRCS_UNSAFE_IsNullRef;
    if (impStackHeight() < (isNull ? 1u : 2u))
        return false;
    const SoaRefOperand* right = impStackTop().seTypeInfo.GetSoaRefOperand();
    const SoaRefOperand* left = isNull ? nullptr : impStackTop(1).seTypeInfo.GetSoaRefOperand();
    if (right == nullptr && left == nullptr)
        return false;

    impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("Compare SoA ref identities"));
    GenTree* rightValue = impPopStack().val;
    GenTree* leftValue = isNull ? gtNewZeroConNode(TYP_BYREF) : impPopStack().val;
    auto part = [&](const SoaRefOperand* row, unsigned SoaRefOperand::* slot, var_types type) {
        const unsigned local = row != nullptr ? row->*slot : BAD_VAR_NUM;
        return local == BAD_VAR_NUM ? gtNewZeroConNode(type) : gtNewLclvNode(local, type);
    };
    auto raw = [&](const SoaRefOperand* row, GenTree* value) {
        return row == nullptr ? value : part(row, &SoaRefOperand::raw, TYP_BYREF);
    };
    auto equal = [&](GenTree* first, GenTree* second) {
        return gtNewOperNode(GT_EQ, TYP_INT, first, second);
    };

    GenTree* rightArray = part(right, &SoaRefOperand::array, TYP_REF);
    GenTree* sameRaw = equal(raw(left, leftValue), raw(right, rightValue));
    GenTree* isRaw = equal(gtCloneExpr(rightArray), gtNewNull());
    GenTree* identity;
    if (left != nullptr && right != nullptr)
    {
        GenTree* leftArray = part(left, &SoaRefOperand::array, TYP_REF);
        GenTree* sameArray = equal(leftArray, rightArray);
        GenTree* sameIndex = equal(part(left, &SoaRefOperand::index, TYP_I_IMPL),
                                   part(right, &SoaRefOperand::index, TYP_I_IMPL));
        GenTree* isLogical = gtNewOperNode(GT_NE, TYP_INT, gtCloneExpr(rightArray), gtNewNull());
        GenTree* bothRaw = gtNewOperNode(GT_AND, TYP_INT, isRaw, sameRaw);
        GenTree* bothLogical = gtNewOperNode(GT_AND, TYP_INT, isLogical, sameIndex);
        GenTree* samePosition = gtNewOperNode(GT_OR, TYP_INT, bothRaw, bothLogical);
        identity = gtNewOperNode(GT_AND, TYP_INT, sameArray, samePosition);
    }
    else
    {
        GenTree* arrayIsNull = left == nullptr ? isRaw : equal(part(left, &SoaRefOperand::array, TYP_REF), gtNewNull());
        identity = gtNewOperNode(GT_AND, TYP_INT, arrayIsNull, sameRaw);
    }
    impPushOnStack(identity, typeInfo(TYP_INT));
    return true;
}

bool Compiler::impConsumeSoaRefCall(const BYTE* callCode, const BYTE* end)
{
    if (impConsumeSoaArgumentList(callCode, end) || impConsumeSharedSoaRefCall(callCode, end))
        return true;
    const unsigned depth = impStackHeight();
    if ((depth == 0 || impStackTop(0).seTypeInfo.GetSoaRefOperand() == nullptr) &&
        (depth < 2 || impStackTop(1).seTypeInfo.GetSoaRefOperand() == nullptr))
        return false;

    if (impConsumeSoaRefIdentity(callCode, end))
        return true;

    CORINFO_CLASS_HANDLE element;
    CORINFO_CALL_INFO bridge;
    if (!impGetSoaRefBridge(callCode, end, &element, &bridge))
        return false;
    const bool returnsRef = SoaBridgeReturnsRef(bridge);

    const unsigned valueCount = (bridge.sig.flags & CORINFO_SIGFLAG_SOA_VALUE_ARG) != 0 ? 1 : 0;
    const bool valueFirst = (bridge.sig.callConv & CORINFO_CALLCONV_SOA_VALUE_FIRST) != 0;
    const bool hasSecondRef = (bridge.sig.flags & CORINFO_SIGFLAG_SOA_SECOND_REF_ARG) != 0;
    const unsigned operandCount = 1 + valueCount + hasSecondRef;
    const unsigned rowOffset = valueFirst ? 0 : operandCount - 1;
    const bool needsReceiver =
        (bridge.methodFlags & (CORINFO_FLG_SOA_ROW_REF_RECEIVER | CORINFO_FLG_SOA_ROW_REF_DELEGATE)) != 0;
    if (depth < operandCount + needsReceiver)
        return false;

    const SoaRefOperand* row = impStackTop(rowOffset).seTypeInfo.GetSoaRefOperand();
    const SoaRefOperand* second = hasSecondRef ? impStackTop().seTypeInfo.GetSoaRefOperand() : nullptr;
    CORINFO_CLASS_HANDLE secondElement = nullptr;
    if (hasSecondRef)
    {
        CORINFO_ARG_LIST_HANDLE arg = bridge.sig.args;
        const unsigned slot = 2 + ((bridge.methodFlags & CORINFO_FLG_SOA_ROW_REF_RECEIVER) != 0);
        for (unsigned i = 0; i < slot; i++)
            arg = info.compCompHnd->getArgNext(arg);
        CORINFO_CLASS_HANDLE array = info.compCompHnd->getArgClass(&bridge.sig, arg);
        if (array == nullptr ||
            info.compCompHnd->getChildType(array, &secondElement) != CORINFO_TYPE_VALUECLASS)
            return false;
    }
    if ((row != nullptr && row->elementClass != element) ||
        (second != nullptr && second->elementClass != secondElement) ||
        (row == nullptr && (!hasSecondRef || !impStackTop(rowOffset).val->TypeIs(TYP_BYREF))) ||
        (hasSecondRef && second == nullptr && !impStackTop().val->TypeIs(TYP_BYREF)) ||
        (valueCount != 0 && impStackTop(valueFirst ? 1 : 0).seTypeInfo.GetSoaRefOperand() != nullptr) ||
        (needsReceiver && !impStackTop(operandCount).val->TypeIs(TYP_REF)))
        return false;

    CORINFO_CALL_INFO ordinary{};
    const bool useOrdinary = !hasSecondRef && (row != nullptr) && (row->raw != BAD_VAR_NUM) &&
                             impGetMixedSoaOrdinaryCall(callCode, bridge, &ordinary);
    if (returnsRef)
    {
        CORINFO_CALL_INFO mixedBridge;
        CORINFO_CLASS_HANDLE mixedElement;
        if (impGetSoaRefBridge(callCode, end, &mixedElement, &mixedBridge, true) && (mixedElement == element))
            bridge = mixedBridge;
    }
    const bool delegatePair = hasSecondRef && (bridge.methodFlags & CORINFO_FLG_SOA_ROW_REF_DELEGATE) != 0;
    const bool needsMixedArgs = hasSecondRef && (delegatePair || (row == nullptr) || (second == nullptr) ||
                                               (row->raw != BAD_VAR_NUM) || (second->raw != BAD_VAR_NUM));
    bool mixedArgs = false;
    if (needsMixedArgs)
    {
        CORINFO_CALL_INFO mixedBridge;
        CORINFO_CLASS_HANDLE mixedElement;
        const bool mixedResult = (delegatePair && returnsRef) ||
                                 (bridge.sig.flags & CORINFO_SIGFLAG_SOA_MIXED_RESULT) != 0;
        if (impGetSoaRefBridge(callCode, end, &mixedElement, &mixedBridge, mixedResult, true) &&
            (mixedElement == element))
        {
            bridge = mixedBridge;
            mixedArgs = true;
        }
        else if (delegatePair || (row == nullptr) || (second == nullptr))
        {
            return false;
        }
    }

    impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("SoA evaluation stack call operands"));
    GenTree* value = valueCount != 0 && !valueFirst ? impPopStack().val : nullptr;
    auto popOrdinary = [&](const SoaRefOperand*& operand, SoaRefOperand& scratch, CORINFO_CLASS_HANDLE type) {
        StackEntry arg = impPopStack();
        if (operand == nullptr)
        {
            const unsigned temp = lvaGrabTemp(true DEBUGARG("SoA bridge ordinary byref"));
            impStoreToTemp(temp, arg.val, CHECK_SPILL_ALL);
            scratch = {type, BAD_VAR_NUM, BAD_VAR_NUM, temp};
            operand = &scratch;
        }
    };
    SoaRefOperand firstScratch;
    SoaRefOperand secondScratch;
    if (hasSecondRef)
        popOrdinary(second, secondScratch, secondElement);
    popOrdinary(row, firstScratch, element);
    if (valueFirst)
        value = impPopStack().val;
    GenTree* receiver = needsReceiver ? impPopStack().val : nullptr;
    if ((row->raw != BAD_VAR_NUM) && !useOrdinary && !mixedArgs)
        impRequireLogicalSoaRef(row->array);
    if ((second != nullptr) && (second->raw != BAD_VAR_NUM) && !mixedArgs)
        impRequireLogicalSoaRef(second->array);
    GenTree* ordinaryReceiver = nullptr;
    if (useOrdinary && (receiver != nullptr))
    {
        const unsigned temp = lvaGrabTemp(true DEBUGARG("Mixed SoA virtual receiver"));
        impStoreToTemp(temp, receiver, CHECK_SPILL_ALL);
        receiver = gtNewLclvNode(temp, TYP_REF);
        ordinaryReceiver = gtNewLclvNode(temp, TYP_REF);
    }
    if (useOrdinary && (value != nullptr))
    {
        const unsigned temp = lvaGrabTemp(true DEBUGARG("mixed ref ordinary value argument"));
        const var_types type = genActualType(value);
        impStoreToTemp(temp, value, CHECK_SPILL_ALL);
        value = gtNewLclvNode(temp, type);
    }
    GenTree* logicalPreparation = nullptr;
    GenTreeCall* call =
        impBuildSoaRefBridgeCall(bridge, row->array, row->index, receiver,
                                 useOrdinary && value != nullptr ? gtCloneExpr(value) : value,
                                 *callCode == CEE_CALLVIRT, second, row->raw, ordinaryReceiver != nullptr,
                                 &logicalPreparation);
    if (returnsRef)
    {
        SoaRefOperand* result = new (this, CMK_ImpStack) SoaRefOperand(impFinishSoaRefCall(
            bridge, call, element, row->array, row->raw, useOrdinary ? &ordinary : nullptr, ordinaryReceiver, value, nullptr,
            logicalPreparation));
        impPushOnStack(gtNewMustThrowException(CORINFO_HELP_THROW_PLATFORM_NOT_SUPPORTED, TYP_BYREF, nullptr),
                       typeInfo(result));
        return true;
    }
    GenTree* result = call;
    if (useOrdinary)
    {
        const var_types retType = call->TypeGet();
        GenTreeCall* ordinaryCall = impBuildSoaOrdinaryCall(ordinary, ordinaryReceiver, row->raw, value, retType);

        GenTree* isLogical = gtNewOperNode(GT_NE, TYP_INT, gtNewLclvNode(row->array, TYP_REF), gtNewNull());
        if (ordinaryReceiver == nullptr)
        {
            isLogical->gtFlags |= GTF_RELOP_SOA_DISPATCH;
            optMethodFlags |= OMF_HAS_SOA_REF_DISPATCH;
        }
        GenTree* logicalCall = call;
        if (logicalPreparation != nullptr)
        {
            logicalCall = gtNewOperNode(GT_COMMA, retType, logicalPreparation, logicalCall);
        }
        GenTreeQmark* selected = gtNewQmarkNode(retType, isLogical, gtNewColonNode(retType, logicalCall, ordinaryCall));
        selected->SetEarlyExpandableQmark();
        optMethodFlags |= OMF_HAS_EARLY_QMARKS;
        if (retType != TYP_VOID)
        {
            const unsigned temp = lvaGrabTemp(true DEBUGARG("mixed ref call result"));
            impStoreToTemp(temp, selected, CHECK_SPILL_ALL);
            result = gtNewLclvNode(temp, retType);
        }
        else
        {
            result = selected;
        }
    }
    if (result->TypeIs(TYP_VOID))
    {
        impAppendTree(result, CHECK_SPILL_ALL, impCurStmtDI);
    }
    else
    {
        if (result == call)
            result = impFixupCallStructReturn(call, bridge.sig.retTypeClass);
        impPushOnStack(result, makeTypeInfo(bridge.sig.retType, bridge.sig.retTypeClass));
    }
    return true;
}

// Discover locals which can capture a SoA array element. The scratch locals
// are shared by all IL blocks, including joins and backedges.
Compiler::SoaRefLocal* Compiler::impFindSoaRefLocals(bool* hasSoaLdelema)
{
    if (JitConfig.ExperimentalSoa() != 1 || compIsForInlining() || opts.IsOSR() || IsAot())
        return nullptr;

    const unsigned localCount = info.compMethodInfo->locals.numArgs;
    bool hasByrefLocals = false;
    for (unsigned local = 0; local < localCount; local++)
        hasByrefLocals |= info.compInitMem && lvaGetDesc(info.compArgsCount + local)->TypeIs(TYP_BYREF);
    bool scanForPatchpoints = false;
#ifdef FEATURE_ON_STACK_REPLACEMENT
    bool canAddOSRPatchpoints = compHasBackwardJump;
#ifdef DEBUG
    canAddOSRPatchpoints |= (JitConfig.JitOffsetOnStackReplacement() >= 0) ||
                            (JitConfig.JitRandomOnStackReplacement() > 0);
#endif
    scanForPatchpoints = opts.jitFlags->IsSet(JitFlags::JIT_FLAG_TIER0) &&
        ((canAddOSRPatchpoints && JitConfig.TC_OnStackReplacement() > 0) || JitConfig.TC_PartialCompilation() > 0) &&
        (memchr(info.compCode, CEE_LDELEMA, info.compILCodeSize) != nullptr);
#endif
    const bool shortBridge = (info.compFlags & CORINFO_FLG_SOA_ROW_REF_BRIDGE) != 0 &&
        (info.compMethodInfo->args.callConv & CORINFO_CALLCONV_SOA_ARG_LIST) == 0;
    if (!hasByrefLocals && !scanForPatchpoints && !shortBridge)
        return nullptr;

    constexpr unsigned maxShortArgs = 3;
    SoaRefLocal* refs = hasByrefLocals || shortBridge
        ? new (this, CMK_ImpStack) SoaRefLocal[localCount + (shortBridge ? maxShortArgs : 0)]
        : nullptr;
    unsigned bridgeArgumentStores = 0;
    CORINFO_CLASS_HANDLE bridgeElement = nullptr;
    const unsigned bridgeRowArg = (info.compFlags & CORINFO_FLG_SOA_ROW_REF_RECEIVER) != 0 ? 1 : 0;
    const unsigned bridgeFlags = info.compMethodInfo->args.flags;
    const bool bridgeValueFirst = (info.compMethodInfo->args.callConv & CORINFO_CALLCONV_SOA_VALUE_FIRST) != 0;
    if (hasByrefLocals && shortBridge)
    {
        CORINFO_SIG_INFO& sig = info.compMethodInfo->args;
        CORINFO_ARG_LIST_HANDLE arg = bridgeRowArg != 0 ? info.compCompHnd->getArgNext(sig.args) : sig.args;
        CORINFO_CLASS_HANDLE array = info.compCompHnd->getArgClass(&sig, arg);
        if (array != nullptr)
            info.compCompHnd->getChildType(array, &bridgeElement);
    }
    struct Dependency
    {
        unsigned source;
        unsigned target;
        bool allowsMixedResult;
        Dependency* next;
    };
    Dependency* dependencies = nullptr;
    for (BasicBlock* block = fgFirstBB; block != nullptr; block = block->Next())
    {
        if (block->HasFlag(BBF_INTERNAL))
            continue;

        const BYTE* code = info.compCode + block->bbCodeOffs;
        const BYTE* end  = info.compCode + block->bbCodeOffsEnd;
        CORINFO_CLASS_HANDLE candidate = nullptr;
        unsigned candidateSource = BAD_VAR_NUM;
        bool allowsMixedResult = false;
        SoaRefValueLoad previousLoad;
        SoaRefValueLoad earlierLoad;
        while (code < end)
        {
            unsigned storeSize = 0;
            const unsigned local = GetSoaRefLocalStore(code, end, &storeSize);
            if (hasByrefLocals && (local < localCount) && lvaGetDesc(info.compArgsCount + local)->TypeIs(TYP_BYREF))
            {
                refs[local].storeCount++;
                if (candidate == nullptr)
                {
                    refs[local].hasOrdinaryStore = true;
                }
                else if ((refs[local].elementClass != nullptr) && (refs[local].elementClass != candidate))
                {
                    refs[local].hasOtherStore = true;
                }
                else
                {
                    refs[local].elementClass = candidate;
                    if (candidateSource == BAD_VAR_NUM)
                    {
                        refs[local].hasCapture = true;
                        refs[local].hasOrdinaryStore |= allowsMixedResult;
                    }
                    else
                        dependencies = new (this, CMK_ImpStack) Dependency{candidateSource, local, allowsMixedResult, dependencies};
                }
            }
            candidate = nullptr;
            candidateSource = BAD_VAR_NUM;
            allowsMixedResult = false;

            const SoaRefValueLoad currentLoad = GetSoaRefValueLoad(code, end);
            OPCODE opcode = static_cast<OPCODE>(*code++);
            if (opcode == CEE_PREFIX1)
            {
                if (code == end)
                    return nullptr;
                opcode = static_cast<OPCODE>(256 + *code++);
            }
            const unsigned size = opcodeSizes[opcode];
            if (end - code < size)
                return nullptr;

            if (shortBridge && ((opcode == CEE_STARG) || (opcode == CEE_STARG_S)))
            {
                const unsigned arg = opcode == CEE_STARG ? getU2LittleEndian(code) : *code;
                if (arg < maxShortArgs)
                    bridgeArgumentStores |= 1u << arg;
            }

            if (hasByrefLocals && ((opcode == CEE_LDLOCA) || (opcode == CEE_LDLOCA_S)))
            {
                const unsigned addressLocal = (opcode == CEE_LDLOCA) ? getU2LittleEndian(code) : *code;
                if (addressLocal < localCount)
                    refs[addressLocal].addressTaken = true;
            }

            if (opcode == CEE_SWITCH)
            {
                const unsigned count = getU4LittleEndian(code);
                code += size;
                if (static_cast<size_t>(end - code) / sizeof(int32_t) < count)
                    return nullptr;
                code += count * sizeof(int32_t);
            }
            else
            {
                if ((bridgeElement != nullptr) && (currentLoad.size != 0) && currentLoad.parameter &&
                    ((currentLoad.number == bridgeRowArg + bridgeValueFirst) ||
                     ((bridgeFlags & CORINFO_SIGFLAG_SOA_SECOND_REF_ARG) != 0 && currentLoad.number == bridgeRowArg + 1)))
                {
                    candidate = bridgeElement;
                    allowsMixedResult = (bridgeFlags & CORINFO_SIGFLAG_SOA_MIXED_ARGS) != 0;
                }
                if (opcode == CEE_LDELEMA)
                {
                    unsigned followingSize = 0;
                    const unsigned dest = GetSoaRefLocalStore(code + size, end, &followingSize);
                    const bool bindsLocal = hasByrefLocals && (dest < localCount) &&
                        lvaGetDesc(info.compArgsCount + dest)->TypeIs(TYP_BYREF) &&
                        !lvaGetDesc(info.compArgsCount + dest)->lvPinned;
                    if (bindsLocal || ((hasByrefLocals || scanForPatchpoints) && !*hasSoaLdelema))
                    {
                        CORINFO_RESOLVED_TOKEN token;
                        impResolveToken(code, &token, CORINFO_TOKENKIND_Class);
                        if ((info.compCompHnd->getClassAttribs(token.hClass) & CORINFO_FLG_SOA_PROTOTYPE) != 0)
                        {
                            *hasSoaLdelema = true;
                            if (bindsLocal)
                                candidate = token.hClass;
                        }
                    }
                }
                if (hasByrefLocals && ((opcode == CEE_CALL) || (opcode == CEE_CALLVIRT)) && (previousLoad.size != 0))
                {
                    unsigned followingSize = 0;
                    const unsigned dest = GetSoaRefLocalStore(code + size, end, &followingSize);
                    if ((dest < localCount) && lvaGetDesc(info.compArgsCount + dest)->TypeIs(TYP_BYREF) &&
                        !lvaGetDesc(info.compArgsCount + dest)->lvPinned)
                    {
                        CORINFO_CALL_INFO bridge;
                        CORINFO_CLASS_HANDLE element;
                        if (impGetSoaRefBridge(code - 1, end, &element, &bridge) && SoaBridgeReturnsRef(bridge) &&
                            (bridge.sig.flags & CORINFO_SIGFLAG_SOA_SECOND_REF_ARG) == 0)
                        {
                            const bool hasValueArg = (bridge.sig.flags & CORINFO_SIGFLAG_SOA_VALUE_ARG) != 0;
                            const bool valueFirst = (bridge.sig.callConv & CORINFO_CALLCONV_SOA_VALUE_FIRST) != 0;
                            const SoaRefValueLoad source = hasValueArg && !valueFirst ? earlierLoad : previousLoad;
                            if (!source.parameter && source.number < localCount)
                            {
                                candidate = element;
                                candidateSource = source.number;
                                CORINFO_CALL_INFO ordinary;
                                allowsMixedResult = impGetMixedSoaOrdinaryCall(code - 1, bridge, &ordinary);
                            }
                        }
                    }
                }
                if (hasByrefLocals && opcode == CEE_CALLI)
                {
                    unsigned followingSize = 0;
                    const unsigned dest = GetSoaRefLocalStore(code + size, end, &followingSize);
                    if (dest < localCount && lvaGetDesc(info.compArgsCount + dest)->TypeIs(TYP_BYREF) &&
                        !lvaGetDesc(info.compArgsCount + dest)->lvPinned)
                    {
                        CORINFO_SIG_INFO sig;
                        eeGetSig(getU4LittleEndian(code), info.compScopeHnd, impTokenLookupContextHandle, &sig);
                        if (!sig.hasThis() && sig.getCallConv() == CORINFO_CALLCONV_DEFAULT)
                        {
                            candidate = impSoaResultElement(sig);
                            allowsMixedResult = candidate != nullptr;
                        }
                    }
                }
                if (hasByrefLocals && candidate == nullptr && (opcode == CEE_CALL || opcode == CEE_CALLVIRT))
                {
                    unsigned followingSize = 0;
                    const unsigned dest = GetSoaRefLocalStore(code + size, end, &followingSize);
                    if (dest < localCount && lvaGetDesc(info.compArgsCount + dest)->TypeIs(TYP_BYREF) &&
                        !lvaGetDesc(info.compArgsCount + dest)->lvPinned)
                    {
                        CORINFO_RESOLVED_TOKEN token;
                        impResolveToken(code, &token, CORINFO_TOKENKIND_Method);
                        if ((info.compCompHnd->getMethodAttribs(token.hMethod) & CORINFO_FLG_SOA_ROW_REF_ENTRY) != 0)
                        {
                            CORINFO_SIG_INFO source;
                            info.compCompHnd->getMethodSig(token.hMethod, &source);
                            if (CORINFO_CLASS_HANDLE element = impSoaResultElement(source))
                            {
                                CORINFO_CALL_INFO bridge;
                                const unsigned flags = CORINFO_CALLINFO_SECURITYCHECKS | CORINFO_CALLINFO_SOA_ROW_REF |
                                                       (opcode == CEE_CALLVIRT ? CORINFO_CALLINFO_CALLVIRT : 0);
                                eeGetCallInfo(&token, nullptr, static_cast<CORINFO_CALLINFO_FLAGS>(flags), &bridge);
                                // A getter with no row input adds only the two result slots.
                                if ((bridge.sig.callConv & CORINFO_CALLCONV_SOA_ARG_LIST) != 0 &&
                                    bridge.accessAllowed == CORINFO_ACCESS_ALLOWED &&
                                    bridge.sig.numArgs == source.numArgs + (source.hasThis() ? 3u : 2u))
                                {
                                    candidate = element;
                                    allowsMixedResult = true;
                                }
                            }
                        }
                    }
                }
                code += size;
            }
            earlierLoad = previousLoad;
            previousLoad = currentLoad;
        }
    }

    if (!hasByrefLocals && !shortBridge)
        return nullptr;

    if (shortBridge && (bridgeFlags & CORINFO_SIGFLAG_SOA_MIXED_ARGS) == 0)
    {
        const unsigned rowArg = bridgeRowArg + bridgeValueFirst;
        const bool twoRows = (bridgeFlags & CORINFO_SIGFLAG_SOA_SECOND_REF_ARG) != 0;
        const unsigned rowStores = bridgeArgumentStores & ((1u << rowArg) | (twoRows ? (1u << (bridgeRowArg + 1)) : 0u));
        if (rowStores != 0)
        {
            for (unsigned arg = 0; arg < maxShortArgs; arg++)
            {
                if ((rowStores & (1u << arg)) != 0)
                {
                    SoaRefLocal& ref = refs[localCount + arg];
                    ref.raw = lvaGrabTemp(true DEBUGARG("Reassigned SoA argument byref"));
                    lvaGetDesc(ref.raw)->lvType = TYP_BYREF;
                }
            }
            for (unsigned local = 0; local < localCount; local++)
                refs[local].hasOrdinaryStore = true;
        }
    }

    // A bridge result can become a row reference only if the call itself
    // can receive a logical reference, including the ref-reassignment case.
    bool changed;
    do
    {
        changed = false;
        for (Dependency* edge = dependencies; edge != nullptr; edge = edge->next)
        {
            SoaRefLocal& source = refs[edge->source];
            SoaRefLocal& target = refs[edge->target];
            if (target.hasOtherStore)
                continue;
            if (source.hasOtherStore || source.elementClass != target.elementClass)
            {
                target.hasOtherStore = true;
                changed = true;
            }
            else
            {
                changed |= (source.hasCapture && !target.hasCapture) ||
                           (edge->allowsMixedResult && !target.hasOrdinaryStore);
                target.hasCapture |= source.hasCapture;
                target.hasOrdinaryStore |= edge->allowsMixedResult;
            }
        }
    } while (changed);
    for (unsigned local = 0; local < localCount; local++)
        refs[local].hasOtherStore |= !refs[local].hasCapture;
    do
    {
        changed = false;
        for (Dependency* edge = dependencies; edge != nullptr; edge = edge->next)
        {
            if (refs[edge->source].hasOtherStore && !refs[edge->target].hasOtherStore)
            {
                refs[edge->target].hasOtherStore = true;
                changed = true;
            }
        }
    } while (changed);

    // Some producers are visible only after the importer builds the evaluation-stack
    // merge, for example a conditional ref assignment. A previously imported use
    // must already know the local's representation when there are several stores.
    const bool canCarryRows = *hasSoaLdelema || (info.compFlags & CORINFO_FLG_SOA_ROW_REF_BRIDGE) != 0;
    if (canCarryRows)
    {
        CORINFO_SIG_INFO& locals = info.compMethodInfo->locals;
        CORINFO_ARG_LIST_HANDLE arg = locals.args;
        for (unsigned local = 0; local < localCount; local++, arg = info.compCompHnd->getArgNext(arg))
        {
            SoaRefLocal& ref = refs[local];
            const LclVarDsc* desc = lvaGetDesc(info.compArgsCount + local);
            if (ref.storeCount < 2 || ref.addressTaken || !desc->TypeIs(TYP_BYREF) || desc->lvPinned ||
                (!ref.hasOtherStore && ref.elementClass != nullptr))
                continue;

            CORINFO_CLASS_HANDLE byref = info.compCompHnd->getArgClass(&locals, arg);
            CORINFO_CLASS_HANDLE element = nullptr;
            if (byref != nullptr && info.compCompHnd->getChildType(byref, &element) == CORINFO_TYPE_VALUECLASS &&
                (info.compCompHnd->getClassAttribs(element) & CORINFO_FLG_SOA_PROTOTYPE) != 0 &&
                (ref.elementClass == nullptr || ref.elementClass == element))
            {
                ref.elementClass = element;
                ref.hasOtherStore = false;
                ref.hasOrdinaryStore = true;
            }
        }
    }

    bool found = false;
    for (unsigned local = 0; local < localCount; local++)
    {
        SoaRefLocal& ref = refs[local];
        if (ref.hasOtherStore || (ref.elementClass == nullptr))
            continue;

        ref.flags = info.compCompHnd->getClassAttribs(ref.elementClass);
        ref.array = lvaGrabTemp(true DEBUGARG("SoA ref local array"));
        ref.index = lvaGrabTemp(true DEBUGARG("SoA ref local index"));
        lvaGetDesc(ref.array)->lvType = TYP_REF;
        lvaGetDesc(ref.index)->lvType = TYP_I_IMPL;
        if (ref.hasOrdinaryStore)
        {
            ref.raw = lvaGrabTemp(true DEBUGARG("Mixed SoA ref local byref"));
            lvaGetDesc(ref.raw)->lvType = TYP_BYREF;
        }
        found = true;
    }
    return found || *hasSoaLdelema || ((info.compFlags & CORINFO_FLG_SOA_ROW_REF_BRIDGE) != 0) ? refs : nullptr;
}

// These direct static accessors can be fully lowered at the call site. The
// logical reference stays a pair, and no byref to a split row crosses an ABI.
OPCODE Compiler::impMatchSoaRefAccessor(const BYTE* call, const BYTE* end,
                                      CORINFO_CLASS_HANDLE elementClass, bool setter, CORINFO_FIELD_INFO* field)
{
    if ((end - call < 1 + sizeof(mdToken)) || (*call != CEE_CALL) ||
        opts.jitFlags->IsSet(JitFlags::JIT_FLAG_NO_INLINING))
        return CEE_NOP;

    CORINFO_RESOLVED_TOKEN methodToken;
    impResolveToken(call + 1, &methodToken, CORINFO_TOKENKIND_Method);
    CORINFO_CALL_INFO callInfo;
    eeGetCallInfo(&methodToken, nullptr, CORINFO_CALLINFO_SECURITYCHECKS, &callInfo);
    const unsigned unsupported = CORINFO_FLG_SYNCH | CORINFO_FLG_DONT_INLINE | CORINFO_FLG_DONT_INLINE_CALLER |
                                 CORINFO_FLG_INTRINSIC | CORINFO_FLG_PINVOKE | CORINFO_FLG_CONSTRUCTOR |
                                 CORINFO_FLG_SHAREDINST;
    CORINFO_SIG_INFO& sig = callInfo.sig;
    if ((callInfo.accessAllowed != CORINFO_ACCESS_ALLOWED) || (callInfo.kind != CORINFO_CALL) ||
        ((callInfo.methodFlags & CORINFO_FLG_STATIC) == 0) || ((callInfo.methodFlags & unsupported) != 0) ||
        ((callInfo.classFlags & CORINFO_FLG_BEFOREFIELDINIT) == 0) ||
        (info.compCompHnd->getMethodClass(callInfo.hMethod) != info.compClassHnd) ||
        (sig.callConv != CORINFO_CALLCONV_DEFAULT) || (sig.numArgs != (setter ? 2u : 1u)) ||
        (setter && sig.retType != CORINFO_TYPE_VOID) ||
        (sig.sigInst.classInstCount != 0) || (sig.sigInst.methInstCount != 0) ||
        (info.compCompHnd->canInline(info.compMethodHnd, callInfo.hMethod) != INLINE_PASS))
        return CEE_NOP;

    CORINFO_CLASS_HANDLE argument = info.compCompHnd->getArgClass(&sig, sig.args);
    CORINFO_CLASS_HANDLE pointee = nullptr;
    if ((argument == nullptr) || (strip(info.compCompHnd->getArgType(&sig, sig.args, nullptr)) != CORINFO_TYPE_BYREF) ||
        (info.compCompHnd->getChildType(argument, &pointee) != CORINFO_TYPE_VALUECLASS) ||
        (pointee != elementClass))
        return CEE_NOP;

    CORINFO_METHOD_INFO method;
    if (!info.compCompHnd->getMethodInfo(callInfo.hMethod, &method, callInfo.contextHandle) ||
        (method.EHcount != 0) || (method.locals.numArgs != 0) || (method.ILCodeSize < 2) ||
        (method.ILCode[0] != CEE_LDARG_0))
        return CEE_NOP;

    auto recordAccessor = [&](OPCODE operation) {
        info.compCompHnd->reportInliningDecision(info.compMethodHnd, callInfo.hMethod, INLINE_PASS,
                                                 "SoA row reference accessor lowered at call site");
        return operation;
    };

    if (!setter && (method.ILCodeSize == 2) && (method.ILCode[1] == CEE_RET) && (sig.retType == CORINFO_TYPE_BYREF))
    {
        CORINFO_CLASS_HANDLE retPointee = nullptr;
        if ((sig.retTypeSigClass != nullptr) &&
            (info.compCompHnd->getChildType(sig.retTypeSigClass, &retPointee) == CORINFO_TYPE_VALUECLASS) &&
            (retPointee == elementClass))
            return recordAccessor(CEE_RET);
    }

    const unsigned operandOffset = setter ? 3 : 2;
    if ((method.ILCodeSize != operandOffset + 1 + sizeof(mdToken)) ||
        (method.ILCode[operandOffset + sizeof(mdToken)] != CEE_RET) ||
        (setter && method.ILCode[1] != CEE_LDARG_1))
        return CEE_NOP;

    const OPCODE operation = static_cast<OPCODE>(method.ILCode[operandOffset - 1]);
    CorInfoType valueType = sig.retType;
    CORINFO_CLASS_HANDLE valueClass = sig.retTypeClass;
    if (setter)
    {
        CORINFO_ARG_LIST_HANDLE arg = info.compCompHnd->getArgNext(sig.args);
        valueType = strip(info.compCompHnd->getArgType(&sig, arg, &valueClass));
    }
    if (operation == (setter ? CEE_STOBJ : CEE_LDOBJ))
    {
        CORINFO_RESOLVED_TOKEN rowToken{};
        rowToken.tokenContext = MAKE_METHODCONTEXT(callInfo.hMethod);
        rowToken.tokenScope = method.scope;
        rowToken.token = getU4LittleEndian(method.ILCode + operandOffset);
        rowToken.tokenType = CORINFO_TOKENKIND_Class;
        info.compCompHnd->resolveToken(&rowToken);
        return ((rowToken.hClass == elementClass) && (valueClass == elementClass) &&
                (valueType == CORINFO_TYPE_VALUECLASS)) ? recordAccessor(operation) : CEE_NOP;
    }
    if ((operation != (setter ? CEE_STFLD : CEE_LDFLD)) && (setter || operation != CEE_LDFLDA))
        return CEE_NOP;

    CORINFO_RESOLVED_TOKEN fieldToken{};
    fieldToken.tokenContext = MAKE_METHODCONTEXT(callInfo.hMethod);
    fieldToken.tokenScope = method.scope;
    fieldToken.token = getU4LittleEndian(method.ILCode + operandOffset);
    fieldToken.tokenType = CORINFO_TOKENKIND_Field;
    info.compCompHnd->resolveToken(&fieldToken);
    const CORINFO_ACCESS_FLAGS access =
        setter ? CORINFO_ACCESS_SET : (operation == CEE_LDFLDA ? CORINFO_ACCESS_ADDRESS : CORINFO_ACCESS_GET);
    eeGetFieldInfo(&fieldToken, access, field);
    if ((field->fieldAccessor != CORINFO_FIELD_INSTANCE) || (field->accessAllowed != CORINFO_ACCESS_ALLOWED) ||
        ((field->fieldFlags & CORINFO_FLG_FIELD_INITCLASS) != 0) ||
        (info.compCompHnd->getFieldClass(fieldToken.hField) != elementClass))
        return CEE_NOP;

    if (operation != CEE_LDFLDA)
        return ((field->fieldType == valueType) && (field->structType == valueClass)) ? recordAccessor(operation) : CEE_NOP;

    CORINFO_CLASS_HANDLE retPointee = nullptr;
    return ((sig.retType == CORINFO_TYPE_BYREF) && (sig.retTypeSigClass != nullptr) &&
            (info.compCompHnd->getChildType(sig.retTypeSigClass, &retPointee) == field->fieldType) &&
            ((field->fieldType != CORINFO_TYPE_VALUECLASS) || (retPointee == field->structType)))
               ? recordAccessor(operation) : CEE_NOP;
}

// A field read from Span<T>[i] needs a single field address. Decode it directly
// from the span's existing byref and layout tag, without recovering the array
// object or passing a logical row reference through a bridge.
unsigned Compiler::impTrySoaSpanFieldLoad(const CORINFO_RESOLVED_TOKEN& getter, const CORINFO_SIG_INFO& sig,
                                         const BYTE* next, const BYTE* end)
{
    if (!opts.OptimizationEnabled() || IsAot() || end - next < 1 + sizeof(mdToken) ||
        (sig.numArgs != 1) || (sig.sigInst.classInstCount != 1) || (sig.retType != CORINFO_TYPE_BYREF) ||
        (impStackHeight() < 2) || !impStackTop(1).val->TypeIs(TYP_BYREF))
        return 0;

    CORINFO_CLASS_HANDLE element = sig.sigInst.classInst[0];
    const unsigned flags = info.compCompHnd->getClassAttribs(element);
    if ((flags & CORINFO_FLG_SOA_PROTOTYPE) == 0)
        return 0;

    const NamedIntrinsic intrinsic = lookupNamedIntrinsic(getter.hMethod);
    if ((intrinsic != NI_System_Span_get_Item) && (intrinsic != NI_System_ReadOnlySpan_get_Item))
        return 0;

    CORINFO_CLASS_HANDLE spanClass = info.compCompHnd->getMethodClass(getter.hMethod);
    // The third field is the SoA start tag. The two-field span layout has no tag.
    if (!isSpanClass(spanClass) || (info.compCompHnd->getClassNumInstanceFields(spanClass) != 3))
        return 0;

    CORINFO_RESOLVED_TOKEN fieldToken{};
    CORINFO_METHOD_HANDLE inlinedAccessor = NO_METHOD_HANDLE;
    unsigned consumed = 1 + sizeof(mdToken);
    if (*next == CEE_LDFLD)
    {
        impResolveToken(next + 1, &fieldToken, CORINFO_TOKENKIND_Field);
    }
    else
    {
        if (end - next < 3 + 2 * sizeof(mdToken) || next[0] != CEE_PREFIX1 || next[1] != (CEE_CONSTRAINED & 0xFF) ||
            next[2 + sizeof(mdToken)] != CEE_CALLVIRT || opts.jitFlags->IsSet(JitFlags::JIT_FLAG_NO_INLINING))
            return 0;

        CORINFO_RESOLVED_TOKEN constraint, accessorToken;
        impResolveToken(next + 2, &constraint, CORINFO_TOKENKIND_Class);
        if (constraint.hClass != element)
            return 0;
        impResolveToken(next + 3 + sizeof(mdToken), &accessorToken, CORINFO_TOKENKIND_Method);
        CORINFO_CALL_INFO accessor;
        eeGetCallInfo(&accessorToken, &constraint, CORINFO_CALLINFO_SECURITYCHECKS | CORINFO_CALLINFO_CALLVIRT,
                      &accessor);
        const unsigned unsupported = CORINFO_FLG_SYNCH | CORINFO_FLG_DONT_INLINE | CORINFO_FLG_DONT_INLINE_CALLER |
                                     CORINFO_FLG_INTRINSIC | CORINFO_FLG_PINVOKE | CORINFO_FLG_CONSTRUCTOR |
                                     CORINFO_FLG_SHAREDINST;
        if ((accessor.accessAllowed != CORINFO_ACCESS_ALLOWED) || (accessor.kind != CORINFO_CALL) ||
            (accessor.thisTransform != CORINFO_NO_THIS_TRANSFORM) || ((accessor.methodFlags & unsupported) != 0) ||
            ((accessor.classFlags & CORINFO_FLG_BEFOREFIELDINIT) == 0) ||
            (accessor.sig.numArgs != 0) || !accessor.sig.hasThis() ||
            (info.compCompHnd->getMethodClass(accessor.hMethod) != element) ||
            (info.compCompHnd->canInline(info.compMethodHnd, accessor.hMethod) != INLINE_PASS))
            return 0;

        CORINFO_METHOD_INFO method;
        if (!info.compCompHnd->getMethodInfo(accessor.hMethod, &method, accessor.contextHandle) ||
            (method.EHcount != 0) || (method.locals.numArgs != 0) || (method.ILCodeSize != 3 + sizeof(mdToken)) ||
            (method.ILCode[0] != CEE_LDARG_0) || (method.ILCode[1] != CEE_LDFLD) ||
            (method.ILCode[2 + sizeof(mdToken)] != CEE_RET))
            return 0;

        fieldToken.tokenContext = MAKE_METHODCONTEXT(accessor.hMethod);
        fieldToken.tokenScope = method.scope;
        fieldToken.token = getU4LittleEndian(method.ILCode + 2);
        fieldToken.tokenType = CORINFO_TOKENKIND_Field;
        info.compCompHnd->resolveToken(&fieldToken);
        inlinedAccessor = accessor.hMethod;
        consumed = 3 + 2 * sizeof(mdToken);
    }

    CORINFO_FIELD_INFO field;
    eeGetFieldInfo(&fieldToken, CORINFO_ACCESS_GET, &field);
    if ((field.fieldAccessor != CORINFO_FIELD_INSTANCE) || (field.accessAllowed != CORINFO_ACCESS_ALLOWED) ||
        ((field.fieldFlags & CORINFO_FLG_FIELD_INITCLASS) != 0) ||
        (info.compCompHnd->getFieldClass(fieldToken.hField) != element))
        return 0;

    if (inlinedAccessor != NO_METHOD_HANDLE)
    {
        info.compCompHnd->reportInliningDecision(info.compMethodHnd, inlinedAccessor, INLINE_PASS,
                                                "SoA span field getter lowered at call site");
    }

    impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("SoA span field operands"));
    unsigned index = lvaGrabTemp(true DEBUGARG("SoA span field index"));
    impStoreToTemp(index, impPopStack().val, CHECK_SPILL_ALL);
    unsigned span = lvaGrabTemp(true DEBUGARG("SoA span address"));
    impStoreToTemp(span, impPopStack().val, CHECK_SPILL_ALL);

    auto useSpanField = [&](unsigned fieldIndex, var_types type) {
        CORINFO_FIELD_HANDLE handle = info.compCompHnd->getFieldInClass(spanClass, fieldIndex);
        GenTreeFieldAddr* addr = gtNewFieldAddrNode(handle, gtNewLclvNode(span, TYP_BYREF),
                                                  info.compCompHnd->getFieldOffset(handle));
        if (fieldIndex == 1)
            addr->SetIsSpanLength(true);
        return gtNewIndir(type, addr);
    };
    GenTree* check = new (this, GT_BOUNDS_CHECK)
        GenTreeBoundsChk(gtNewLclvNode(index, TYP_INT), useSpanField(1, TYP_INT), SCK_RNGCHK_FAIL);
    impAppendTree(check, CHECK_SPILL_ALL, impCurStmtDI);

    unsigned anchor = lvaGrabTemp(true DEBUGARG("SoA span data anchor"));
    impStoreToTemp(anchor, useSpanField(0, TYP_BYREF), CHECK_SPILL_ALL);
    unsigned start = lvaGrabTemp(true DEBUGARG("SoA span start"));
    impStoreToTemp(start, useSpanField(2, TYP_INT), CHECK_SPILL_ALL);

    ClassLayout* layout = nullptr;
    const var_types type = TypeHandleToVarType(field.fieldType, field.structType, &layout);
    const unsigned fieldSize = layout == nullptr ? genTypeSize(type) : layout->GetSize();
    const unsigned rowStride =
        ((flags & CORINFO_FLG_SOA_OFFSET_LOW_MASK) | ((flags & CORINFO_FLG_SOA_OFFSET_HIGH_MASK) >> 4)) * 4;
    const bool column = field.offset >= rowStride;
    auto scale = [&](GenTree* value, unsigned multiplier) {
        return gtNewOperNode(GT_MUL, TYP_I_IMPL, gtNewCastNode(TYP_I_IMPL, value, true, TYP_I_IMPL),
                             gtNewIconNode(multiplier, TYP_I_IMPL));
    };
    auto address = [&](GenTree* offset) {
        return gtNewOperNode(GT_ADD, TYP_BYREF, gtNewLclvNode(anchor, TYP_BYREF), offset);
    };

    GenTree* rawOffset = scale(gtNewLclvNode(index, TYP_INT), info.compCompHnd->getClassSize(element));
    rawOffset = gtNewOperNode(GT_ADD, TYP_I_IMPL, rawOffset, gtNewIconNode(field.offset, TYP_I_IMPL));
    GenTree* row = gtNewOperNode(GT_ADD, TYP_INT, gtNewLclvNode(index, TYP_INT), gtNewLclvNode(start, TYP_INT));
    row = gtNewOperNode(GT_SUB, TYP_INT, row, gtNewIconNode(1));
    GenTree* soaOffset = scale(row, column ? fieldSize : rowStride);
    if (column)
    {
        // SoA spans anchor their byref at Array.GetRawData(), whose first field is the array length.
        GenTree* capacity = gtNewIndir(TYP_INT, gtNewLclvNode(anchor, TYP_BYREF));
        soaOffset = gtNewOperNode(GT_ADD, TYP_I_IMPL, soaOffset, scale(capacity, field.offset));
    }
    const unsigned dataOffset = OFFSETOF__CORINFO_Array__data - SIZEOF__CORINFO_Object;
    soaOffset = gtNewOperNode(GT_ADD, TYP_I_IMPL, soaOffset,
                             gtNewIconNode(dataOffset + (column ? 0 : field.offset), TYP_I_IMPL));
    GenTree* isSoa = gtNewOperNode(GT_NE, TYP_INT, gtNewLclvNode(start, TYP_INT), gtNewIconNode(0));
    GenTreeQmark* selected =
        gtNewQmarkNode(TYP_BYREF, isSoa, gtNewColonNode(TYP_BYREF, address(soaOffset), address(rawOffset)));
    selected->SetEarlyExpandableQmark();
    optMethodFlags |= OMF_HAS_EARLY_QMARKS;
    unsigned selectedLocal = lvaGrabTemp(true DEBUGARG("SoA span field address"));
    impStoreToTemp(selectedLocal, selected, CHECK_SPILL_ALL);
    impPushOnStack(gtNewLoadValueNode(type, layout, gtNewLclvNode(selectedLocal, TYP_BYREF)),
                   makeTypeInfo(field.fieldType, field.structType));
    return consumed;
}

void Compiler::impImportBlockCode(BasicBlock* block, SoaRefLocal* soaRefs, bool hasSoaLdelema)
{
#define _impResolveToken(kind) impResolveToken(codeAddr, &resolvedToken, kind)

#ifdef DEBUG

    if (verbose)
    {
        printf("\nImporting " FMT_BB " (PC=%03u) of '%s'", block->bbNum, block->bbCodeOffs, info.compFullName);
    }
#endif

    unsigned                     nxtStmtIndex = impInitBlockLineInfo();
    IL_OFFSET                    nxtStmtOffs;
    CorInfoHelpFunc              helper;
    CorInfoIsAccessAllowedResult accessAllowedResult;
    CORINFO_HELPER_DESC          calloutHelper;
    const BYTE*                  lastLoadToken = nullptr;

    SoaRefLocal bridgeArgument;
    SoaRefLocal bridgeSecondArgument;
    const bool isSoaBridge = (info.compFlags & CORINFO_FLG_SOA_ROW_REF_BRIDGE) != 0;
    const bool generalBridge = isSoaBridge && (info.compMethodInfo->args.callConv & CORINFO_CALLCONV_SOA_ARG_LIST) != 0;
    SoaArgumentSlot* generalSlots = nullptr;
    SoaRefLocal* generalRows = nullptr;
    unsigned generalCount = 0;
    const bool bridgeHasReceiver = isSoaBridge && (info.compFlags & CORINFO_FLG_SOA_ROW_REF_RECEIVER) != 0;
    const unsigned bridgeRowArg = bridgeHasReceiver ? 1 : 0;
    const bool bridgeDummyReceiver = (info.compMethodInfo->args.callConv & CORINFO_CALLCONV_SOA_DELEGATE_RECEIVER) != 0;
    const unsigned bridgePhysicalRowArg = bridgeHasReceiver || bridgeDummyReceiver ? 1 : 0;
    const bool bridgeValueFirst = isSoaBridge &&
                                  (info.compMethodInfo->args.callConv & CORINFO_CALLCONV_SOA_VALUE_FIRST) != 0;
    const bool bridgeHasValueArg = isSoaBridge && (info.compMethodInfo->args.flags & CORINFO_SIGFLAG_SOA_VALUE_ARG) != 0;
    const bool bridgeHasSecondRef =
        isSoaBridge && (info.compMethodInfo->args.flags & CORINFO_SIGFLAG_SOA_SECOND_REF_ARG) != 0;
    const bool bridgeHasMixedArgs =
        isSoaBridge && (info.compMethodInfo->args.flags & CORINFO_SIGFLAG_SOA_MIXED_ARGS) != 0;
    const bool returnsSoaRef = isSoaBridge && (info.compMethodInfo->args.flags & CORINFO_SIGFLAG_SOA_REF_RESULT) != 0;
    const bool returnsMixedRef = isSoaBridge && (info.compMethodInfo->args.flags & CORINFO_SIGFLAG_SOA_MIXED_RESULT) != 0;
    const unsigned unboundBridgeArgs =
        bridgeRowArg + bridgeDummyReceiver + 2 + bridgeHasValueArg +
        2 * bridgeHasSecondRef + returnsSoaRef + returnsMixedRef +
        2 * bridgeHasMixedArgs;
    const bool bridgeBoundValue = bridgeValueFirst && bridgeDummyReceiver &&
                                  info.compMethodInfo->args.numArgs < unboundBridgeArgs;
    const unsigned expectedBridgeArgs = unboundBridgeArgs - bridgeBoundValue;
    const unsigned bridgeOutIndex = generalBridge ? info.compMethodInfo->args.numArgs - 2
                                                  : expectedBridgeArgs - 1 - returnsMixedRef;
    if (generalBridge)
    {
        CORINFO_SIG_INFO& sig = info.compMethodInfo->args;
        generalSlots = new (this, CMK_ImpStack) SoaArgumentSlot[sig.numArgs];
        CORINFO_SIG_INFO inputSig = sig;
        if (returnsSoaRef)
            inputSig.numArgs -= 2;
        if (bridgeHasReceiver || bridgeDummyReceiver)
        {
            inputSig.args = info.compCompHnd->getArgNext(inputSig.args);
            inputSig.numArgs--;
        }
        generalCount = impDecodeSoaArguments(&inputSig, generalSlots);
        generalRows = new (this, CMK_ImpStack) SoaRefLocal[generalCount];
        for (unsigned i = 0; i < generalCount; i++)
        {
            SoaArgumentSlot& slot = generalSlots[i];
            slot.physical += bridgeHasReceiver || bridgeDummyReceiver;
            if (slot.element == nullptr)
                continue;
            SoaRefLocal& row = generalRows[i];
            row.elementClass = slot.element;
            row.flags = info.compCompHnd->getClassAttribs(slot.element);
            row.array = compMapILargNum(slot.physical);
            row.index = compMapILargNum(slot.physical + 1);
            row.raw = compMapILargNum(slot.physical + 2);
        }
    }
    else if (isSoaBridge)
    {
        CORINFO_SIG_INFO& sig = info.compMethodInfo->args;
        CORINFO_ARG_LIST_HANDLE arrayArg = bridgePhysicalRowArg != 0 ? info.compCompHnd->getArgNext(sig.args) : sig.args;
        CORINFO_CLASS_HANDLE arrayClass = info.compCompHnd->getArgClass(&sig, arrayArg);
        if ((sig.numArgs != expectedBridgeArgs) || (arrayClass == nullptr) ||
            (info.compCompHnd->getChildType(arrayClass, &bridgeArgument.elementClass) != CORINFO_TYPE_VALUECLASS))
            BADCODE("Invalid SoA managed ref bridge signature");
        bridgeArgument.flags = info.compCompHnd->getClassAttribs(bridgeArgument.elementClass);
        if ((bridgeArgument.flags & CORINFO_FLG_SOA_PROTOTYPE) == 0)
            BADCODE("SoA managed ref bridge without SoA layout");
        bridgeArgument.array = compMapILargNum(bridgePhysicalRowArg);
        bridgeArgument.index = compMapILargNum(bridgePhysicalRowArg + 1);
        auto shortArgumentRaw = [&](unsigned source, unsigned physical) {
            if (bridgeHasMixedArgs)
                return compMapILargNum(physical);
            return soaRefs == nullptr ? BAD_VAR_NUM : soaRefs[info.compMethodInfo->locals.numArgs + source].raw;
        };
        bridgeArgument.raw = shortArgumentRaw(bridgeRowArg + bridgeValueFirst, bridgePhysicalRowArg + 2);
        if (bridgeHasSecondRef)
        {
            bridgeSecondArgument = bridgeArgument;
            const unsigned secondSlot = bridgePhysicalRowArg + 2 + bridgeHasMixedArgs;
            CORINFO_ARG_LIST_HANDLE secondArg = arrayArg;
            for (unsigned i = bridgePhysicalRowArg; i < secondSlot; i++)
                secondArg = info.compCompHnd->getArgNext(secondArg);
            CORINFO_CLASS_HANDLE secondArray = info.compCompHnd->getArgClass(&sig, secondArg);
            if ((secondArray == nullptr) ||
                (info.compCompHnd->getChildType(secondArray, &bridgeSecondArgument.elementClass) != CORINFO_TYPE_VALUECLASS))
                BADCODE("Invalid second SoA managed ref bridge argument");
            bridgeSecondArgument.flags = info.compCompHnd->getClassAttribs(bridgeSecondArgument.elementClass);
            if ((bridgeSecondArgument.flags & CORINFO_FLG_SOA_PROTOTYPE) == 0)
                BADCODE("Second SoA managed ref bridge argument without SoA layout");
            bridgeSecondArgument.array = compMapILargNum(secondSlot);
            bridgeSecondArgument.index = compMapILargNum(secondSlot + 1);
            bridgeSecondArgument.raw = shortArgumentRaw(bridgeRowArg + 1, bridgePhysicalRowArg + 5);
        }
    }
    const BYTE*                  soaStoreToken = nullptr;
    const BYTE*                  soaSecondStoreToken = nullptr;

    /* Get the tree list started */

    impBeginTreeList();

    // Spill-clique locals are assigned on every incoming edge. Snapshot them at
    // block entry so rewrites at a backedge cannot clobber another stack operand.
    for (unsigned level = 0; level < stackState.esStackDepth; level++)
    {
        StackEntry& entry = stackState.esStack[level];
        if (const SoaRefOperand* source = entry.seTypeInfo.GetSoaRefOperand())
        {
            const unsigned array = lvaGrabTemp(true DEBUGARG("Incoming SoA stack array"));
            const unsigned index = lvaGrabTemp(true DEBUGARG("Incoming SoA stack index"));
            const unsigned raw = lvaGrabTemp(true DEBUGARG("Incoming SoA stack byref"));
            impStoreToTemp(array, gtNewLclvNode(source->array, TYP_REF), CHECK_SPILL_NONE);
            impStoreToTemp(index, gtNewLclvNode(source->index, TYP_I_IMPL), CHECK_SPILL_NONE);
            impStoreToTemp(raw, gtNewLclvNode(source->raw, TYP_BYREF), CHECK_SPILL_NONE);
            entry.seTypeInfo = typeInfo(new (this, CMK_ImpStack) SoaRefOperand{source->elementClass, array, index, raw});
        }
    }

    // Validate the coordinates in every logical argument before importing the original body.
    if (isSoaBridge && (block->bbCodeOffs == 0))
    {
        auto checkArrayIndex = [&](const SoaRefLocal& arg) {
            GenTree* indexAddr = gtNewArrayIndexAddr(gtNewLclvNode(arg.array, TYP_REF),
                                                     gtNewLclvNode(arg.index, TYP_I_IMPL), TYP_INT, nullptr);
            GenTree* check = gtUnusedValNode(indexAddr);
            if (arg.IsMixed())
            {
                GenTree* isLogical = gtNewOperNode(GT_NE, TYP_INT, gtNewLclvNode(arg.array, TYP_REF), gtNewNull());
                GenTreeQmark* selected = gtNewQmarkNode(TYP_VOID, isLogical,
                                                         gtNewColonNode(TYP_VOID, check, gtNewNothingNode()));
                selected->SetEarlyExpandableQmark();
                optMethodFlags |= OMF_HAS_EARLY_QMARKS;
                check = selected;
            }
            impAppendTree(check, CHECK_SPILL_ALL, impCurStmtDI);
        };
        if (generalBridge)
        {
            for (unsigned i = 0; i < generalCount; i++)
                if (generalRows[i].IsLogical())
                    checkArrayIndex(generalRows[i]);
        }
        else
        {
            if (!bridgeHasMixedArgs && bridgeArgument.IsMixed())
                impStoreToTemp(bridgeArgument.raw, gtNewZeroConNode(TYP_BYREF), CHECK_SPILL_ALL);
            checkArrayIndex(bridgeArgument);
            if (bridgeHasSecondRef)
            {
                if (!bridgeHasMixedArgs && bridgeSecondArgument.IsMixed())
                    impStoreToTemp(bridgeSecondArgument.raw, gtNewZeroConNode(TYP_BYREF), CHECK_SPILL_ALL);
                checkArrayIndex(bridgeSecondArgument);
            }
        }
    }

#ifdef FEATURE_ON_STACK_REPLACEMENT

    bool enableOSR =
        (soaRefs == nullptr) && !hasSoaLdelema && !isSoaBridge && !opts.compDbgCode &&
        opts.jitFlags->IsSet(JitFlags::JIT_FLAG_TIER0) && (JitConfig.TC_OnStackReplacement() > 0);
    bool enablePartialCompilation =
        !hasSoaLdelema && (soaRefs == nullptr) && !isSoaBridge &&
        opts.jitFlags->IsSet(JitFlags::JIT_FLAG_TIER0) && (JitConfig.TC_PartialCompilation() > 0);

#ifdef DEBUG

    // Optionally suppress patchpoints by method hash
    //
    static ConfigMethodRange JitEnablePatchpointRange;
    JitEnablePatchpointRange.EnsureInit(JitConfig.JitEnablePatchpointRange());
    const unsigned hash    = impInlineRoot()->info.compMethodHash();
    const bool     inRange = JitEnablePatchpointRange.Contains(hash);
    enableOSR &= inRange;
    enablePartialCompilation &= inRange;
#endif // DEBUG

    if (enableOSR)
    {
        // We don't inline at Tier0, if we do, we may need rethink our approach.
        // Could probably support inlines that don't introduce flow.
        //
        assert(!compIsForInlining());

        // OSR is not yet supported for methods with explicit tail calls.
        //
        // But we also do not have to switch these methods to be optimized, as we should be
        // able to avoid getting trapped in Tier0 code by normal call counting.
        // So instead, just suppress adding patchpoints.
        //
        if (!compTailPrefixSeen)
        {
            // We only need to add patchpoints if the method can loop.
            //
            if (compHasBackwardJump)
            {
                assert(compCanHavePatchpoints());

                // By default we use the "adaptive" strategy.
                //
                // This can create both source and target patchpoints within a given
                // loop structure, which isn't ideal, but is not incorrect. We will
                // just have some extra Tier0 overhead.
                //
                // Todo: implement support for mid-block patchpoints. If `block`
                // is truly a backedge source (and not in a handler) then we should be
                // able to find a stack empty point somewhere in the block.
                //
                const int patchpointStrategy      = JitConfig.TC_PatchpointStrategy();
                bool      addPatchpoint           = false;
                bool      mustUseTargetPatchpoint = false;

                switch (patchpointStrategy)
                {
                    default:
                    {
                        // Patchpoints at backedge sources, if possible, otherwise targets.
                        //
                        addPatchpoint           = block->HasFlag(BBF_BACKWARD_JUMP_SOURCE);
                        mustUseTargetPatchpoint = (stackState.esStackDepth != 0) || block->hasHndIndex();
                        break;
                    }

                    case 1:
                    {
                        // Patchpoints at stackempty backedge targets.
                        // Note if we have loops where the IL stack is not empty on the backedge we can't patchpoint
                        // them.
                        //
                        // We should not have allowed OSR if there were backedges in handlers.
                        //
                        assert(!block->hasHndIndex());
                        addPatchpoint = block->HasFlag(BBF_BACKWARD_JUMP_TARGET) && (stackState.esStackDepth == 0);
                        break;
                    }

                    case 2:
                    {
                        // Adaptive strategy.
                        //
                        // Patchpoints at backedge targets if there are multiple backedges,
                        // otherwise at backedge sources, if possible. Note a block can be both; if so we
                        // just need one patchpoint.
                        //
                        if (block->HasFlag(BBF_BACKWARD_JUMP_TARGET))
                        {
                            // We don't know backedge count, so just use ref count.
                            //
                            addPatchpoint = (block->bbRefs > 1) && (stackState.esStackDepth == 0);
                        }

                        if (!addPatchpoint && block->HasFlag(BBF_BACKWARD_JUMP_SOURCE))
                        {
                            addPatchpoint           = true;
                            mustUseTargetPatchpoint = (stackState.esStackDepth != 0) || block->hasHndIndex();

                            // Also force target patchpoint if target block has multiple (backedge) preds.
                            //
                            if (!mustUseTargetPatchpoint)
                            {
                                for (BasicBlock* const succBlock : block->Succs())
                                {
                                    if ((succBlock->bbNum <= block->bbNum) && (succBlock->bbRefs > 1))
                                    {
                                        mustUseTargetPatchpoint = true;
                                        break;
                                    }
                                }
                            }
                        }
                        break;
                    }
                }

                if (addPatchpoint)
                {
                    if (mustUseTargetPatchpoint)
                    {
                        // We wanted a source patchpoint, but could not have one.
                        // So, add patchpoints to the backedge targets.
                        //
                        for (BasicBlock* const succBlock : block->Succs())
                        {
                            if (succBlock->bbNum <= block->bbNum)
                            {
                                // The succBlock had better agree it's a target.
                                //
                                assert(succBlock->HasFlag(BBF_BACKWARD_JUMP_TARGET));

                                // We may already have decided to put a patchpoint in succBlock. If not, add one.
                                //
                                if (succBlock->HasFlag(BBF_OSR_PATCHPOINT))
                                {
                                    // In some cases the target may not be stack-empty at entry.
                                    // If so, we will bypass patchpoints for this backedge.
                                    //
                                    if (succBlock->bbStackDepthOnEntry() > 0)
                                    {
                                        JITDUMP("\nCan't set source patchpoint at " FMT_BB ", can't use target " FMT_BB
                                                " as it has non-empty stack on entry.\n",
                                                block->bbNum, succBlock->bbNum);
                                    }
                                    else
                                    {
                                        JITDUMP("\nCan't set source patchpoint at " FMT_BB ", using target " FMT_BB
                                                " instead\n",
                                                block->bbNum, succBlock->bbNum);

                                        assert(!succBlock->hasHndIndex());
                                        succBlock->SetFlags(BBF_OSR_PATCHPOINT);
                                    }
                                }
                            }
                        }
                    }
                    else
                    {
                        assert(!block->hasHndIndex());
                        block->SetFlags(BBF_OSR_PATCHPOINT);
                    }

                    setMethodHasPatchpoint();
                }
            }
            else
            {
                // Should not see backward branch targets w/o backwards branches.
                // So if !compHasBackwardsBranch, these flags should never be set.
                //
                assert(!block->HasAnyFlag(BBF_BACKWARD_JUMP_TARGET | BBF_BACKWARD_JUMP_SOURCE));
            }
        }

#ifdef DEBUG
        // As a stress test, we can place patchpoints at the start of any block
        // that is a stack empty point and is not within a handler.
        //
        // Todo: enable for mid-block stack empty points too.
        //
        const int  offsetOSR    = JitConfig.JitOffsetOnStackReplacement();
        const int  randomOSR    = JitConfig.JitRandomOnStackReplacement();
        const bool tryOffsetOSR = offsetOSR >= 0;
        const bool tryRandomOSR = randomOSR > 0;

        if (compCanHavePatchpoints() && (tryOffsetOSR || tryRandomOSR) && (stackState.esStackDepth == 0) &&
            !block->hasHndIndex() && !block->HasFlag(BBF_OSR_PATCHPOINT))
        {
            // Block start can have a patchpoint. See if we should add one.
            //
            bool addPatchpoint = false;

            // Specific offset?
            //
            if (tryOffsetOSR)
            {
                if (impCurOpcOffs == (unsigned)offsetOSR)
                {
                    addPatchpoint = true;
                }
            }
            // Random?
            //
            else
            {
                // Reuse the random inliner's random state.
                // Note m_inlineStrategy is always created, even if we're not inlining.
                //
                CLRRandom* const random      = impInlineRoot()->m_inlineStrategy->GetRandom(randomOSR);
                const int        randomValue = (int)random->Next(100);

                addPatchpoint = (randomValue < randomOSR);
            }

            if (addPatchpoint)
            {
                block->SetFlags(BBF_OSR_PATCHPOINT);
                setMethodHasPatchpoint();
            }

            JITDUMP("\n** %s patchpoint%s added to " FMT_BB " (il offset %u)\n", tryOffsetOSR ? "offset" : "random",
                    addPatchpoint ? "" : " not", block->bbNum, impCurOpcOffs);
        }

#endif // DEBUG
    }

    // Mark stack-empty rare blocks to be considered for partial compilation.
    //
    // Ideally these are conditionally executed blocks -- if the method is going
    // to unconditionally throw, there's not as much to be gained by deferring jitting.
    // For now, we just screen out the entry bb.
    //
    // In general we might want track all the IL stack empty points so we can
    // propagate rareness back through flow and place the partial compilation patchpoints "earlier"
    // so there are fewer overall.
    //
    // Note unlike OSR, it's ok to forgo these.
    //
    // For runtime async we cannot allow partial compilation as that removes IR from the blocks
    // that we need to do proper liveness analysis.
    //
    if (enablePartialCompilation && compCanHavePatchpoints() && !compTailPrefixSeen && !compIsAsync() &&
        (stackState.esStackDepth == 0) && !block->HasFlag(BBF_OSR_PATCHPOINT) && !block->hasHndIndex())
    {
        // Is this block a good place for partial compilation?
        //
        bool addPartialCompilationPatchpoint = (block != fgFirstBB) && block->isRunRarely();

#ifdef DEBUG
        // Stress mode
        //
        const char* reason                   = "rarely run";
        const int   randomPartialCompilation = JitConfig.JitRandomPartialCompilation();
        if (randomPartialCompilation > 0)
        {
            // Reuse the random inliner's random state.
            // Note m_inlineStrategy is always created, even if we're not inlining.
            //
            CLRRandom* const random      = impInlineRoot()->m_inlineStrategy->GetRandom(randomPartialCompilation);
            const int        randomValue = (int)random->Next(100);

            addPartialCompilationPatchpoint = (randomValue < randomPartialCompilation);
            reason                          = "randomly chosen";
        }
#endif

        if (addPartialCompilationPatchpoint)
        {
            JITDUMP("\nBlock " FMT_BB " (%s) will be a partial compilation patchpoint -- not importing\n", block->bbNum,
                    reason);
            block->SetFlags(BBF_PARTIAL_COMPILATION_PATCHPOINT);
            setMethodHasPatchpoint();

            // Block will no longer flow to any of its successors.
            //
            for (BasicBlock* const succ : block->Succs())
            {
                // We may have degenerate flow, make sure to fully remove
                fgRemoveAllRefPreds(succ, block);
            }

            // Change block to BBJ_THROW so we won't trigger importation of successors.
            //
            block->SetKindAndTargetEdge(BBJ_THROW);

            // If this method has a explicit generic context, the only uses of it may be in
            // the IL for this block. So assume it's used.
            //
            if (info.compMethodInfo->options &
                (CORINFO_GENERICS_CTXT_FROM_METHODDESC | CORINFO_GENERICS_CTXT_FROM_METHODTABLE))
            {
                lvaGenericsContextInUse = true;
            }

            return;
        }
    }

#endif // FEATURE_ON_STACK_REPLACEMENT

    /* Walk the opcodes that comprise the basic block */

    const BYTE* codeAddr = info.compCode + block->bbCodeOffs;
    const BYTE* codeEndp = info.compCode + block->bbCodeOffsEnd;

    IL_OFFSET opcodeOffs    = block->bbCodeOffs;
    IL_OFFSET lastSpillOffs = opcodeOffs;

    signed jmpDist;

    /* remember the start of the delegate creation sequence (used for verification) */
    const BYTE* delegateCreateStart = nullptr;

    int  prefixFlags = 0;
    bool explicitTailCall, constraintCall, readonlyCall;

    unsigned numArgs = info.compArgsCount;

    const BYTE* soaRefStoreToken = nullptr;
    auto physicalOrdinaryArgument = [&](unsigned arg) {
        if (generalBridge)
        {
            if (bridgeHasReceiver && arg == 0)
                return 0u;
            const unsigned source = arg - bridgeHasReceiver;
            if (source < generalCount && !generalRows[source].IsLogical())
                return generalSlots[source].physical;
        }
        else if (bridgeHasReceiver && arg == 0)
            return bridgeDummyReceiver ? bridgePhysicalRowArg + 2 : 0u;
        else if (bridgeHasValueArg && arg == bridgeRowArg + !bridgeValueFirst)
            return bridgeBoundValue ? 0u : bridgePhysicalRowArg + 2;
        return static_cast<unsigned>(BAD_VAR_NUM);
    };
    auto storeLogicalRef = [&](const SoaRefLocal& target) {
        const SoaRefOperand* operand = impStackTop().seTypeInfo.GetSoaRefOperand();
        impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("SoA ref reassignment"));
        if (operand != nullptr)
        {
            if (operand->elementClass != target.elementClass || (operand->raw != BAD_VAR_NUM && !target.IsMixed()))
                BADCODE("Incompatible reassignment of a SoA row reference");

            impPopStack(1);
            impStoreToTemp(target.array, gtNewLclvNode(operand->array, TYP_REF), CHECK_SPILL_ALL);
            impStoreToTemp(target.index, gtNewLclvNode(operand->index, TYP_I_IMPL), CHECK_SPILL_ALL);
            if (target.IsMixed())
            {
                GenTree* raw = operand->raw == BAD_VAR_NUM ? gtNewZeroConNode(TYP_BYREF)
                                                         : gtNewLclvNode(operand->raw, TYP_BYREF);
                impStoreToTemp(target.raw, raw, CHECK_SPILL_ALL);
            }
        }
        else
        {
            if (!target.IsMixed())
                BADCODE("Reassignment of a SoA row reference");

            GenTree* raw = impPopStack().val;
            if (!raw->TypeIs(TYP_BYREF))
                BADCODE("Invalid ordinary reference assigned to a mixed SoA reference");
            impStoreToTemp(target.raw, raw, CHECK_SPILL_ALL);
            impStoreToTemp(target.array, gtNewNull(), CHECK_SPILL_ALL);
        }
    };
    const SoaRefLocal* soaRefStore = nullptr;
    const BYTE* soaBridgeReturnToken = nullptr;
    const BYTE* soaRefSetterToken = nullptr;
    var_types soaRefSetterType = TYP_UNDEF;
    ClassLayout* soaRefSetterLayout = nullptr;

    /* Now process all the opcodes in the block */

    var_types callTyp    = TYP_COUNT;
    OPCODE    prevOpcode = CEE_ILLEGAL;

    if (!block->CatchTypeIs(BBCT_NONE))
    {
        if (info.compStmtOffsetsImplicit & ICorDebugInfo::CALL_SITE_BOUNDARIES)
        {
            impCurStmtOffsSet(block->bbCodeOffs);
        }

        // We will spill the GT_CATCH_ARG and the input of the BB_QMARK block
        // to a temp. This is a trade off for code simplicity
        impSpillSpecialSideEff();
    }

    CORINFO_RESOLVED_TOKEN constrainedResolvedToken = {};

    while (codeAddr < codeEndp)
    {
#ifdef FEATURE_READYTORUN
        bool usingReadyToRunHelper = false;
#endif
        CORINFO_RESOLVED_TOKEN resolvedToken;
        CORINFO_CALL_INFO      callInfo;
        CORINFO_FIELD_INFO     fieldInfo;

        typeInfo tiRetVal = typeInfo(); // Default type info

        //---------------------------------------------------------------------

        /* We need to restrict the max tree depth as many of the Compiler
           functions are recursive. We do this by spilling the stack */

        if (stackState.esStackDepth)
        {
            /* Has it been a while since we last saw a non-empty stack (which
               guarantees that the tree depth isnt accumulating. */

            if ((opcodeOffs - lastSpillOffs) > MAX_TREE_SIZE && impCanSpillNow(prevOpcode))
            {
                impSpillStackEnsure();
                lastSpillOffs = opcodeOffs;
            }
        }
        else
        {
            lastSpillOffs   = opcodeOffs;
            impBoxTempInUse = false; // nothing on the stack, box temp OK to use again
        }

        /* Compute the current instr offset */

        opcodeOffs = (IL_OFFSET)(codeAddr - info.compCode);

#ifndef DEBUG
        if (opts.compDbgInfo)
#endif
        {
            nxtStmtOffs =
                (nxtStmtIndex < info.compStmtOffsetsCount) ? info.compStmtOffsets[nxtStmtIndex] : BAD_IL_OFFSET;

            /* Have we reached the next stmt boundary ? */

            if (nxtStmtOffs != BAD_IL_OFFSET && opcodeOffs >= nxtStmtOffs)
            {
                assert(nxtStmtOffs == info.compStmtOffsets[nxtStmtIndex]);

                if (stackState.esStackDepth != 0 && opts.compDbgCode)
                {
                    /* We need to provide accurate IP-mapping at this point.
                       So spill anything on the stack so that it will form
                       gtStmts with the correct stmt offset noted */

                    impSpillStackEnsure(true);
                }

                // Have we reported debug info for any tree?

                if (impCurStmtDI.IsValid() && opts.compDbgCode)
                {
                    GenTree* placeHolder = new (this, GT_NO_OP) GenTree(GT_NO_OP, TYP_VOID);
                    impAppendTree(placeHolder, CHECK_SPILL_NONE, impCurStmtDI);

                    assert(!impCurStmtDI.IsValid());
                }

                if (!impCurStmtDI.IsValid())
                {
                    /* Make sure that nxtStmtIndex is in sync with opcodeOffs.
                       If opcodeOffs has gone past nxtStmtIndex, catch up */

                    while ((nxtStmtIndex + 1) < info.compStmtOffsetsCount &&
                           info.compStmtOffsets[nxtStmtIndex + 1] <= opcodeOffs)
                    {
                        nxtStmtIndex++;
                    }

                    /* Go to the new stmt */

                    impCurStmtOffsSet(info.compStmtOffsets[nxtStmtIndex]);

                    /* Update the stmt boundary index */

                    nxtStmtIndex++;
                    assert(nxtStmtIndex <= info.compStmtOffsetsCount);

                    /* Are there any more line# entries after this one? */

                    if (nxtStmtIndex < info.compStmtOffsetsCount)
                    {
                        /* Remember where the next line# starts */

                        nxtStmtOffs = info.compStmtOffsets[nxtStmtIndex];
                    }
                    else
                    {
                        /* No more line# entries */

                        nxtStmtOffs = BAD_IL_OFFSET;
                    }
                }
            }
            else if ((info.compStmtOffsetsImplicit & ICorDebugInfo::STACK_EMPTY_BOUNDARIES) &&
                     (stackState.esStackDepth == 0))
            {
                /* At stack-empty locations, we have already added the tree to
                   the stmt list with the last offset. We just need to update
                   impCurStmtDI
                 */

                impCurStmtOffsSet(opcodeOffs);
            }
            else if ((info.compStmtOffsetsImplicit & ICorDebugInfo::CALL_SITE_BOUNDARIES) &&
                     impOpcodeIsCallSiteBoundary(prevOpcode))
            {
                /* Make sure we have a type cached */
                assert(callTyp != TYP_COUNT);

                if (callTyp == TYP_VOID)
                {
                    impCurStmtOffsSet(opcodeOffs);
                }
                else if (opts.compDbgCode)
                {
                    impSpillStackEnsure(true);
                    impCurStmtOffsSet(opcodeOffs);
                }
            }
            else if ((info.compStmtOffsetsImplicit & ICorDebugInfo::NOP_BOUNDARIES) && (prevOpcode == CEE_NOP))
            {
                if (opts.compDbgCode)
                {
                    impSpillStackEnsure(true);
                }

                impCurStmtOffsSet(opcodeOffs);
            }

            assert(!impCurStmtDI.IsValid() || (nxtStmtOffs == BAD_IL_OFFSET) ||
                   (impCurStmtDI.GetLocation().GetOffset() <= nxtStmtOffs));
        }

        CORINFO_CLASS_HANDLE clsHnd       = DUMMY_INIT(NULL);
        CORINFO_CLASS_HANDLE ldelemClsHnd = NO_CLASS_HANDLE;
        CORINFO_CLASS_HANDLE stelemClsHnd = DUMMY_INIT(NULL);

        var_types lclTyp, ovflType = TYP_UNKNOWN;
        GenTree*  op1           = DUMMY_INIT(NULL);
        GenTree*  op2           = DUMMY_INIT(NULL);
        GenTree*  newObjThisPtr = DUMMY_INIT(NULL);
        bool      uns           = DUMMY_INIT(false);
        bool      isLocal       = false;
        const SoaRefLocal* logicalRef = nullptr;

        /* Get the next opcode and the size of its parameters */

        OPCODE opcode = (OPCODE)getU1LittleEndian(codeAddr);
        codeAddr += sizeof(int8_t);

#ifdef DEBUG
        impCurOpcOffs = (IL_OFFSET)(codeAddr - info.compCode - 1);
        JITDUMP("\n    [%2u] %3u (0x%03x) ", stackState.esStackDepth, impCurOpcOffs, impCurOpcOffs);
#endif

    DECODE_OPCODE:

        // Return if any previous code has caused inline to fail.
        if (compDonotInline())
        {
            return;
        }

        /* Get the size of additional parameters */

        signed int sz = opcodeSizes[opcode];

#ifdef DEBUG
        clsHnd  = NO_CLASS_HANDLE;
        lclTyp  = TYP_COUNT;
        callTyp = TYP_COUNT;

        impCurOpcOffs = (IL_OFFSET)(codeAddr - info.compCode - 1);
        impCurOpcName = opcodeNames[opcode];

        if (verbose && (opcode != CEE_PREFIX1))
        {
            printf("%s", impCurOpcName);
        }

        /* Use assertImp() to display the opcode */

        op1 = op2 = nullptr;
#endif

        /* See what kind of an opcode we have, then */

        unsigned mflags   = 0;
        unsigned clsFlags = 0;

        switch (opcode)
        {
            unsigned  lclNum;
            var_types type;

            GenTree*   op3;
            genTreeOps oper;

            int val;

            CORINFO_SIG_INFO     sig;
            IL_OFFSET            jmpAddr;
            bool                 ovfl, unordered, callNode;
            CORINFO_CLASS_HANDLE tokenType;

            union
            {
                int     intVal;
                float   fltVal;
                int64_t lngVal;
                double  dblVal;
            } cval;

            case CEE_PREFIX1:
                opcode     = (OPCODE)(getU1LittleEndian(codeAddr) + 256);
                opcodeOffs = (IL_OFFSET)(codeAddr - info.compCode);
                codeAddr += sizeof(int8_t);
                goto DECODE_OPCODE;

            SPILL_APPEND:
                impAppendTree(op1, CHECK_SPILL_ALL, impCurStmtDI);
                goto DONE_APPEND;

            APPEND:
                impAppendTree(op1, CHECK_SPILL_NONE, impCurStmtDI);
                goto DONE_APPEND;

            DONE_APPEND:
#ifdef DEBUG
                // Remember at which BC offset the tree was finished
                impNoteLastILoffs();
#endif
                break;

            case CEE_LDNULL:
                impPushOnStack(gtNewIconNode(0, TYP_REF), typeInfo(TYP_REF));
                break;

            case CEE_LDC_I4_M1:
            case CEE_LDC_I4_0:
            case CEE_LDC_I4_1:
            case CEE_LDC_I4_2:
            case CEE_LDC_I4_3:
            case CEE_LDC_I4_4:
            case CEE_LDC_I4_5:
            case CEE_LDC_I4_6:
            case CEE_LDC_I4_7:
            case CEE_LDC_I4_8:
                cval.intVal = (opcode - CEE_LDC_I4_0);
                assert(-1 <= cval.intVal && cval.intVal <= 8);
                goto PUSH_I4CON;

            case CEE_LDC_I4_S:
                cval.intVal = getI1LittleEndian(codeAddr);
                goto PUSH_I4CON;
            case CEE_LDC_I4:
                cval.intVal = getI4LittleEndian(codeAddr);
                goto PUSH_I4CON;
            PUSH_I4CON:
                JITDUMP(" %d", cval.intVal);
                impPushOnStack(gtNewIconNode(cval.intVal), typeInfo(TYP_INT));
                break;

            case CEE_LDC_I8:
                cval.lngVal = getI8LittleEndian(codeAddr);
                JITDUMP(" 0x%016llx", (unsigned long long)cval.lngVal);
                impPushOnStack(gtNewLconNode(cval.lngVal), typeInfo(TYP_LONG));
                break;

            case CEE_LDC_R8:
                cval.dblVal = getR8LittleEndian(codeAddr);
                JITDUMP(" %#.17g", cval.dblVal);
                impPushOnStack(gtNewDconNodeD(cval.dblVal), typeInfo(TYP_DOUBLE));
                break;

            case CEE_LDC_R4:
            {
                GenTree* dcon = gtNewDconNodeF(getR4LittleEndian(codeAddr));
                cval.dblVal   = dcon->AsDblCon()->DconValue();
                impPushOnStack(dcon, typeInfo(TYP_DOUBLE));
                JITDUMP(" %#.17g", cval.dblVal);
                break;
            }

            case CEE_LDSTR:
                val = getU4LittleEndian(codeAddr);
                JITDUMP(" %08X", val);
                impPushOnStack(gtNewSconNode(val, info.compScopeHnd), tiRetVal);
                break;

            case CEE_LDARG:
                lclNum = getU2LittleEndian(codeAddr);
                JITDUMP(" %u", lclNum);
                goto LOAD_ARG;

            case CEE_LDARG_S:
                lclNum = getU1LittleEndian(codeAddr);
                JITDUMP(" %u", lclNum);
                goto LOAD_ARG;

            case CEE_LDARG_0:
            case CEE_LDARG_1:
            case CEE_LDARG_2:
            case CEE_LDARG_3:
                lclNum = (opcode - CEE_LDARG_0);
                assert(lclNum >= 0 && lclNum < 4);
            LOAD_ARG:
                if (generalBridge)
                {
                    if (bridgeHasReceiver && lclNum == 0)
                    {
                        impLoadArg(0, opcodeOffs + sz + 1);
                        break;
                    }
                    lclNum -= bridgeHasReceiver;
                    if (lclNum >= generalCount)
                        BADCODE("Invalid SoA bridge argument index");
                    if (generalRows[lclNum].IsLogical())
                    {
                        logicalRef = &generalRows[lclNum];
                        goto LOAD_LOGICAL_REF;
                    }
                    impLoadArg(generalSlots[lclNum].physical, opcodeOffs + sz + 1);
                    break;
                }
                if (isSoaBridge && (!bridgeHasReceiver || lclNum != 0))
                {
                    if (bridgeHasValueArg && lclNum == bridgeRowArg + !bridgeValueFirst)
                    {
                        impLoadArg(bridgeBoundValue ? 0 : bridgePhysicalRowArg + 2, opcodeOffs + sz + 1);
                        break;
                    }
                    if (bridgeHasSecondRef && lclNum == bridgeRowArg + 1)
                    {
                        logicalRef = &bridgeSecondArgument;
                        goto LOAD_LOGICAL_REF;
                    }
                    if (lclNum != bridgeRowArg + bridgeValueFirst)
                        BADCODE("Invalid logical argument of a SoA ref bridge");
                    logicalRef = &bridgeArgument;
                    goto LOAD_LOGICAL_REF;
                }
                impLoadArg(isSoaBridge && bridgeHasReceiver && bridgeDummyReceiver ? bridgePhysicalRowArg + 2 : lclNum,
                           opcodeOffs + sz + 1);
                break;

            case CEE_LDLOC:
                lclNum = getU2LittleEndian(codeAddr);
                JITDUMP(" %u", lclNum);
                goto LOC_LD;

            case CEE_LDLOC_S:
                lclNum = getU1LittleEndian(codeAddr);
                JITDUMP(" %u", lclNum);
                goto LOC_LD;

            case CEE_LDLOC_0:
            case CEE_LDLOC_1:
            case CEE_LDLOC_2:
            case CEE_LDLOC_3:
                lclNum = (opcode - CEE_LDLOC_0);
                assert(lclNum >= 0 && lclNum < 4);
            LOC_LD:
                if ((soaRefs == nullptr) || (lclNum >= info.compMethodInfo->locals.numArgs) || !soaRefs[lclNum].IsLogical())
                {
                    if ((soaRefs != nullptr) && (lclNum < info.compMethodInfo->locals.numArgs))
                    {
                        SoaRefLocal& ref = soaRefs[lclNum];
                        if (ref.storeCount == 1 && !ref.addressTaken)
                        {
                            if (ref.ordinaryReadBlock == nullptr)
                                ref.ordinaryReadBlock = block;
                            ref.readInOtherBlock |= ref.ordinaryReadBlock != block;
                            ref.firstOrdinaryRead = min(ref.firstOrdinaryRead, opcodeOffs);
                        }
                    }
                    impLoadLoc(lclNum, opcodeOffs + sz + 1);
                    break;
                }
                logicalRef = &soaRefs[lclNum];
            LOAD_LOGICAL_REF:
                {
                    const SoaRefLocal& ref = *logicalRef;
                    const BYTE* next = codeAddr + sz;
                    if (returnsSoaRef && (next < codeEndp) && (*next == CEE_RET))
                    {
                        impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("SoA ref bridge return"));
                        if (ref.IsMixed() && !returnsMixedRef)
                            impRequireLogicalSoaRef(ref.array);
                        GenTree* outIndex = gtNewLclvNode(compMapILargNum(bridgeOutIndex), TYP_BYREF);
                        GenTree* index = gtNewLclvNode(ref.index, TYP_I_IMPL);
                        impAppendTree(gtNewStoreIndNode(TYP_I_IMPL, outIndex, index), CHECK_SPILL_ALL, impCurStmtDI);
                        if (returnsMixedRef && ref.IsMixed())
                        {
                            GenTree* outRaw = gtNewLclvNode(compMapILargNum(bridgeOutIndex + 1), TYP_BYREF);
                            GenTree* raw = gtNewLclvNode(ref.raw, TYP_BYREF);
                            impAppendTree(gtNewStoreIndNode(TYP_BYREF, outRaw, raw, GTF_IND_TGT_NOT_HEAP),
                                          CHECK_SPILL_ALL, impCurStmtDI);
                        }
                        impPushOnStack(gtNewLclvNode(ref.array, TYP_REF),
                                       makeTypeInfo(CORINFO_TYPE_CLASS, info.compMethodInfo->args.retTypeClass));
                        soaBridgeReturnToken = next + 1;
                        break;
                    }

                    CORINFO_CALL_INFO bridge;
                    CORINFO_CLASS_HANDLE bridgeElement = nullptr;
                    const BYTE* bridgeCall = next;
                    unsigned valueLocal = BAD_VAR_NUM;
                    bool useBridge = impGetSoaRefBridge(bridgeCall, codeEndp, &bridgeElement, &bridge) &&
                                     (bridge.sig.flags & (CORINFO_SIGFLAG_SOA_VALUE_ARG |
                                                          CORINFO_SIGFLAG_SOA_SECOND_REF_ARG)) == 0;
                    if (!useBridge)
                    {
                        const SoaRefValueLoad load = GetSoaRefValueLoad(next, codeEndp);
                        if (load.size != 0)
                        {
                            bridgeCall += load.size;
                            if (impGetSoaRefBridge(bridgeCall, codeEndp, &bridgeElement, &bridge) &&
                                (bridge.sig.flags & CORINFO_SIGFLAG_SOA_VALUE_ARG) != 0 &&
                                (bridge.sig.callConv & CORINFO_CALLCONV_SOA_VALUE_FIRST) == 0)
                            {
                                if (load.parameter)
                                {
                                    if (!isSoaBridge && load.number < info.compILargsCount)
                                        valueLocal = compMapILargNum(load.number);
                                    else if (bridgeHasReceiver && load.number == 0)
                                        valueLocal = compMapILargNum(0);
                                    else if (bridgeHasValueArg && load.number == bridgeRowArg + !bridgeValueFirst)
                                        valueLocal = compMapILargNum(bridgeBoundValue ? 0 : bridgePhysicalRowArg + 2);
                                }
                                else if (load.number < info.compMethodInfo->locals.numArgs)
                                {
                                    valueLocal = info.compArgsCount + load.number;
                                }
                                if (valueLocal != BAD_VAR_NUM)
                                {
                                    var_types type = lvaGetDesc(valueLocal)->TypeGet();
                                    useBridge = (type != TYP_BYREF) && !varTypeIsStruct(type);
                                }
                            }
                        }
                    }

                    if (useBridge && (bridgeElement == ref.elementClass) && (!ref.IsMixed() || SoaBridgeReturnsRef(bridge)))
                    {
                        const unsigned callSize = static_cast<unsigned>(bridgeCall - next) + 1 + sizeof(mdToken);
                        GenTree* ordinaryReceiver = nullptr;
                        auto newBridgeCall = [&](bool useOrdinary = false) {
                            impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("SoA ref managed bridge call"));
                            if (ref.IsMixed() && !useOrdinary)
                                impRequireLogicalSoaRef(ref.array);
                            GenTree* value = nullptr;
                            if (valueLocal != BAD_VAR_NUM)
                                value = gtNewLclvNode(valueLocal, lvaGetDesc(valueLocal)->TypeGet());
                            const bool needsReceiver =
                                (bridge.methodFlags & (CORINFO_FLG_SOA_ROW_REF_RECEIVER | CORINFO_FLG_SOA_ROW_REF_DELEGATE)) != 0;
                            GenTree* receiver = needsReceiver ? impPopStack().val : nullptr;
                            if (useOrdinary && (receiver != nullptr))
                            {
                                const unsigned temp = lvaGrabTemp(true DEBUGARG("Mixed SoA virtual receiver"));
                                impStoreToTemp(temp, receiver, CHECK_SPILL_ALL);
                                receiver = gtNewLclvNode(temp, TYP_REF);
                                ordinaryReceiver = gtNewLclvNode(temp, TYP_REF);
                            }
                            return impBuildSoaRefBridgeCall(bridge, ref.array, ref.index, receiver, value,
                                                            *bridgeCall == CEE_CALLVIRT, nullptr, BAD_VAR_NUM,
                                                            ordinaryReceiver != nullptr);
                        };
                        if (!SoaBridgeReturnsRef(bridge))
                        {
                            const var_types type = JITtype2varType(bridge.sig.retType);
                            GenTreeCall* call = newBridgeCall();
                            if (type == TYP_VOID)
                            {
                                impAppendTree(call, CHECK_SPILL_ALL, impCurStmtDI);
                            }
                            else
                            {
                                GenTree* value = impFixupCallStructReturn(call, bridge.sig.retTypeClass);
                                impPushOnStack(value, makeTypeInfo(bridge.sig.retType, bridge.sig.retTypeClass));
                            }
                            sz += callSize;
                            break;
                        }

                        unsigned storeSize = 0;
                        const unsigned local = GetSoaRefLocalStore(next + callSize, codeEndp, &storeSize);
                        CORINFO_CALL_INFO ordinary{};
                        const bool useOrdinary = ref.IsMixed() && impGetMixedSoaOrdinaryCall(bridgeCall, bridge, &ordinary);
                        if ((soaRefs != nullptr) && (local < info.compMethodInfo->locals.numArgs) &&
                            soaRefs[local].IsLogical() && (soaRefs[local].elementClass == bridgeElement) &&
                            (!useOrdinary || soaRefs[local].IsMixed()))
                        {
                            const SoaRefLocal& target = soaRefs[local];
                            if (target.IsMixed())
                            {
                                CORINFO_CALL_INFO mixedBridge;
                                CORINFO_CLASS_HANDLE mixedElement;
                                if (impGetSoaRefBridge(bridgeCall, codeEndp, &mixedElement, &mixedBridge, true) &&
                                    (mixedElement == bridgeElement))
                                    bridge = mixedBridge;
                            }
                            GenTreeCall* call = newBridgeCall(useOrdinary);
                            GenTree* ordinaryValue = useOrdinary && valueLocal != BAD_VAR_NUM
                                ? gtNewLclvNode(valueLocal, lvaGetDesc(valueLocal)->TypeGet()) : nullptr;
                            SoaRefOperand result = impFinishSoaRefCall(
                                bridge, call, bridgeElement, ref.array, ref.raw, useOrdinary ? &ordinary : nullptr,
                                ordinaryReceiver, ordinaryValue);
                            impStoreToTemp(target.array, gtNewLclvNode(result.array, TYP_REF), CHECK_SPILL_ALL);
                            impStoreToTemp(target.index, gtNewLclvNode(result.index, TYP_I_IMPL), CHECK_SPILL_ALL);
                            if (target.IsMixed())
                                impStoreToTemp(target.raw, result.raw == BAD_VAR_NUM ? gtNewZeroConNode(TYP_BYREF)
                                                                                   : gtNewLclvNode(result.raw, TYP_BYREF),
                                               CHECK_SPILL_ALL);
                            sz += callSize + storeSize;
                            break;
                        }
                    }
                    CORINFO_FIELD_INFO callField;
                    OPCODE callUse = impMatchSoaRefAccessor(next, codeEndp, ref.elementClass, false, &callField);
                    while (callUse == CEE_RET)
                    {
                        // An identity return forwards the logical reference to its next consumer.
                        const unsigned size = 1 + sizeof(mdToken);
                        next += size;
                        sz += size;
                        callUse = impMatchSoaRefAccessor(next, codeEndp, ref.elementClass, false, &callField);
                    }
                    if (codeEndp - next >= 1 + sizeof(mdToken))
                    {
                        const OPCODE use = callUse == CEE_NOP ? static_cast<OPCODE>(*next) : callUse;
                        if (use == CEE_LDFLD || use == CEE_LDFLDA)
                        {
                            const bool addressOnly = use == CEE_LDFLDA;
                            CORINFO_FIELD_INFO field;
                            bool compatible = callUse != CEE_NOP;
                            if (compatible)
                            {
                                field = callField;
                            }
                            else
                            {
                                CORINFO_RESOLVED_TOKEN fieldToken;
                                impResolveToken(next + 1, &fieldToken, CORINFO_TOKENKIND_Field);
                                eeGetFieldInfo(&fieldToken, addressOnly ? CORINFO_ACCESS_ADDRESS : CORINFO_ACCESS_GET,
                                               &field);
                                compatible = (field.fieldAccessor == CORINFO_FIELD_INSTANCE) &&
                                             (field.accessAllowed == CORINFO_ACCESS_ALLOWED) &&
                                             ((field.fieldFlags & CORINFO_FLG_FIELD_INITCLASS) == 0) &&
                                             (info.compCompHnd->getFieldClass(fieldToken.hField) == ref.elementClass);
                            }
                            if (compatible)
                            {
                                impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("SoA ref local field access"));
                                ClassLayout* layout = nullptr;
                                var_types type = TypeHandleToVarType(field.fieldType, field.structType, &layout);
                                unsigned size = layout == nullptr ? genTypeSize(type) : layout->GetSize();
                                GenTree* address = impSoaFieldAddress(
                                    ref.flags, field.offset, size, gtNewLclvNode(ref.array, TYP_REF),
                                    gtNewLclvNode(ref.index, TYP_I_IMPL), ref.raw);
                                GenTree* result = addressOnly ? address
                                    : type == TYP_STRUCT ? gtNewBlkIndir(layout, address) : gtNewIndir(type, address);
                                impPushOnStack(result, addressOnly ? typeInfo(TYP_BYREF)
                                                                  : makeTypeInfo(field.fieldType, field.structType));
                                sz += 1 + sizeof(mdToken);
                                break;
                            }
                        }
                        else if (use == CEE_LDOBJ)
                        {
                            bool compatible = callUse != CEE_NOP;
                            if (!compatible)
                            {
                                CORINFO_RESOLVED_TOKEN row;
                                impResolveToken(next + 1, &row, CORINFO_TOKENKIND_Class);
                                compatible = row.hClass == ref.elementClass;
                            }
                            if (compatible)
                            {
                                impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("SoA ref local row read"));
                                GenTree* value = impSoaArrayAccess(
                                    ref.elementClass, ref.flags, gtNewLclvNode(ref.array, TYP_REF),
                                    gtNewLclvNode(ref.index, TYP_I_IMPL), nullptr, ref.raw);
                                impPushOnStack(value, makeTypeInfo(ref.elementClass));
                                sz += 1 + sizeof(mdToken);
                                break;
                            }
                        }

                        // A single argument/local load cannot consume the placeholder.
                        // The immediately following stobj/stfld is intercepted in this block.
                        if ((use >= CEE_LDARG_0 && use <= CEE_LDLOC_3) || use == CEE_LDARG_S || use == CEE_LDLOC_S)
                        {
                            const BYTE* store = next + 1 + opcodeSizes[use];
                            if (codeEndp - store >= 1 + sizeof(mdToken))
                            {
                                const OPCODE setter =
                                    impMatchSoaRefAccessor(store, codeEndp, ref.elementClass, true, &callField);
                                if ((setter == CEE_STOBJ) || (setter == CEE_STFLD))
                                {
                                    soaRefSetterToken = store + 1;
                                    soaRefStore = &ref;
                                    soaRefSetterType = TYP_UNDEF;
                                    if (setter == CEE_STOBJ)
                                    {
                                        impPushOnStack(gtNewNull(), typeInfo(TYP_BYREF));
                                    }
                                    else
                                    {
                                        impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("SoA ref local setter"));
                                        soaRefSetterType =
                                            TypeHandleToVarType(callField.fieldType, callField.structType, &soaRefSetterLayout);
                                        const unsigned size = (soaRefSetterLayout == nullptr) ? genTypeSize(soaRefSetterType)
                                                                                             : soaRefSetterLayout->GetSize();
                                        GenTree* address = impSoaFieldAddress(
                                            ref.flags, callField.offset, size, gtNewLclvNode(ref.array, TYP_REF),
                                            gtNewLclvNode(ref.index, TYP_I_IMPL), ref.raw);
                                        impPushOnStack(address, typeInfo(TYP_BYREF));
                                    }
                                    break;
                                }
                                if (*store == CEE_STOBJ)
                                {
                                    CORINFO_RESOLVED_TOKEN row;
                                    impResolveToken(store + 1, &row, CORINFO_TOKENKIND_Class);
                                    if (row.hClass == ref.elementClass)
                                    {
                                        soaRefStoreToken = store + 1;
                                        soaRefStore = &ref;
                                        impPushOnStack(gtNewNull(), typeInfo(TYP_BYREF));
                                        break;
                                    }
                                }
                                else if (*store == CEE_STFLD)
                                {
                                    CORINFO_RESOLVED_TOKEN fieldToken;
                                    impResolveToken(store + 1, &fieldToken, CORINFO_TOKENKIND_Field);
                                    CORINFO_FIELD_INFO field;
                                    eeGetFieldInfo(&fieldToken, CORINFO_ACCESS_SET, &field);
                                    if (field.fieldAccessor == CORINFO_FIELD_INSTANCE &&
                                        field.accessAllowed == CORINFO_ACCESS_ALLOWED &&
                                        (field.fieldFlags & CORINFO_FLG_FIELD_INITCLASS) == 0 &&
                                        info.compCompHnd->getFieldClass(fieldToken.hField) == ref.elementClass)
                                    {
                                        impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("SoA ref local field store"));
                                        ClassLayout* layout = nullptr;
                                        var_types type = TypeHandleToVarType(field.fieldType, field.structType, &layout);
                                        unsigned size = layout == nullptr ? genTypeSize(type) : layout->GetSize();
                                        GenTree* address = impSoaFieldAddress(
                                            ref.flags, field.offset, size, gtNewLclvNode(ref.array, TYP_REF),
                                            gtNewLclvNode(ref.index, TYP_I_IMPL), ref.raw);
                                        unsigned temp = lvaGrabTemp(true DEBUGARG("SoA ref local field store"));
                                        impStoreToTemp(temp, address, CHECK_SPILL_ALL);
                                        impPushOnStack(gtNewLclvNode(temp, TYP_BYREF), typeInfo(TYP_BYREF));
                                        soaStoreToken = store + 1;
                                        break;
                                    }
                                }
                            }
                        }
                    }
                    // Preserve the logical argument independently of any later
                    // reassignment while the remaining call operands are evaluated.
                    impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("SoA evaluation stack reference"));
                    unsigned array = lvaGrabTemp(true DEBUGARG("SoA evaluation stack array"));
                    unsigned index = lvaGrabTemp(true DEBUGARG("SoA evaluation stack index"));
                    impStoreToTemp(array, gtNewLclvNode(ref.array, TYP_REF), CHECK_SPILL_ALL);
                    impStoreToTemp(index, gtNewLclvNode(ref.index, TYP_I_IMPL), CHECK_SPILL_ALL);
                    unsigned raw = BAD_VAR_NUM;
                    if (ref.IsMixed())
                    {
                        raw = lvaGrabTemp(true DEBUGARG("Mixed SoA evaluation stack byref"));
                        impStoreToTemp(raw, gtNewLclvNode(ref.raw, TYP_BYREF), CHECK_SPILL_ALL);
                    }
                    SoaRefOperand* operand = new (this, CMK_ImpStack) SoaRefOperand{ref.elementClass, array, index, raw};
                    impPushOnStack(gtNewMustThrowException(CORINFO_HELP_THROW_PLATFORM_NOT_SUPPORTED,
                                                           TYP_BYREF, nullptr),
                                   typeInfo(operand));
                    break;
                }
            case CEE_STARG:
                lclNum = getU2LittleEndian(codeAddr);
                goto STARG;

            case CEE_STARG_S:
                lclNum = getU1LittleEndian(codeAddr);
            STARG:
                if (isSoaBridge)
                {
                    const SoaRefLocal* target = nullptr;
                    if (generalBridge && lclNum >= bridgeRowArg && lclNum - bridgeRowArg < generalCount)
                        target = &generalRows[lclNum - bridgeRowArg];
                    else if (!generalBridge && lclNum == bridgeRowArg + bridgeValueFirst)
                        target = &bridgeArgument;
                    else if (!generalBridge && bridgeHasSecondRef && lclNum == bridgeRowArg + 1)
                        target = &bridgeSecondArgument;
                    if (target != nullptr && target->IsLogical())
                    {
                        storeLogicalRef(*target);
                        break;
                    }
                    lclNum = physicalOrdinaryArgument(lclNum);
                    if (lclNum == BAD_VAR_NUM)
                        BADCODE("Reassignment of a logical SoA argument");
                }
                JITDUMP(" %u", lclNum);

                if (compIsForInlining())
                {
                    if (lclNum >= impInlineInfo->argCnt)
                    {
                        compInlineResult->NoteFatal(InlineObservation::CALLEE_BAD_ARGUMENT_NUMBER);
                        return;
                    }

                    op1 = impInlineFetchArg(impInlineInfo->inlArgInfo[lclNum], impInlineInfo->lclVarInfo[lclNum]);
                    noway_assert(op1->OperIs(GT_LCL_VAR));
                    lclNum = op1->AsLclVar()->GetLclNum();

                    goto VAR_ST_VALID;
                }

                if (lclNum >= info.compILargsCount)
                {
                    BADCODE("Bad IL");
                }

                lclNum = compMapILargNum(lclNum); // account for possible hidden param
                assertImp(lclNum < numArgs);

                if (lclNum == info.compThisArg)
                {
                    lclNum = lvaArg0Var;
                }

                // We should have seen this arg write in the prescan
                assert(lvaTable[lclNum].lvHasILStoreOp);

                goto VAR_ST;

            case CEE_STLOC:
                lclNum  = getU2LittleEndian(codeAddr);
                isLocal = true;
                JITDUMP(" %u", lclNum);
                goto LOC_ST;

            case CEE_STLOC_S:
                lclNum  = getU1LittleEndian(codeAddr);
                isLocal = true;
                JITDUMP(" %u", lclNum);
                goto LOC_ST;

            case CEE_STLOC_0:
            case CEE_STLOC_1:
            case CEE_STLOC_2:
            case CEE_STLOC_3:
                isLocal = true;
                lclNum  = (opcode - CEE_STLOC_0);
                assert(lclNum >= 0 && lclNum < 4);

            LOC_ST:
                if ((soaRefs != nullptr) && (lclNum < info.compMethodInfo->locals.numArgs) && !soaRefs[lclNum].IsLogical())
                {
                    SoaRefLocal& target = soaRefs[lclNum];
                    const SoaRefOperand* source = impStackTop().seTypeInfo.GetSoaRefOperand();
                    // The current block is rebuilt on reimport. A previous ordinary use
                    // after this sole assignment in this block will be rebuilt as well.
                    const bool usesCanBeRebuilt = (target.ordinaryReadBlock == nullptr) ||
                        ((target.ordinaryReadBlock == block) && !target.readInOtherBlock && (opcodeOffs < target.firstOrdinaryRead));
                    if ((source != nullptr) && (target.storeCount == 1) && !target.addressTaken && usesCanBeRebuilt &&
                        !lvaGetDesc(info.compArgsCount + lclNum)->lvPinned)
                    {
                        CORINFO_SIG_INFO& locals = info.compMethodInfo->locals;
                        CORINFO_ARG_LIST_HANDLE arg = locals.args;
                        for (unsigned i = 0; i < lclNum; i++)
                            arg = info.compCompHnd->getArgNext(arg);
                        CORINFO_CLASS_HANDLE byref = info.compCompHnd->getArgClass(&locals, arg);
                        CORINFO_CLASS_HANDLE pointee;
                        if ((byref != nullptr) &&
                            (info.compCompHnd->getChildType(byref, &pointee) == CORINFO_TYPE_VALUECLASS) &&
                            (pointee == source->elementClass))
                        {
                            target.elementClass = pointee;
                            target.flags = info.compCompHnd->getClassAttribs(pointee);
                            target.array = lvaGrabTemp(true DEBUGARG("Adopted SoA ref local array"));
                            target.index = lvaGrabTemp(true DEBUGARG("Adopted SoA ref local index"));
                            target.raw = lvaGrabTemp(true DEBUGARG("Adopted SoA ref local byref"));
                        }
                    }
                }
                if ((soaRefs != nullptr) && (lclNum < info.compMethodInfo->locals.numArgs) && soaRefs[lclNum].IsLogical())
                {
                    storeLogicalRef(soaRefs[lclNum]);
                    break;
                }
                if (compIsForInlining())
                {
                    if (lclNum >= info.compMethodInfo->locals.numArgs)
                    {
                        compInlineResult->NoteFatal(InlineObservation::CALLEE_BAD_LOCAL_NUMBER);
                        return;
                    }

                    lclTyp = impInlineInfo->lclVarInfo[lclNum + impInlineInfo->argCnt].lclTypeInfo;

                    /* Have we allocated a temp for this local? */

                    lclNum = impInlineFetchLocal(lclNum DEBUGARG("Inline stloc first use temp"));

                    goto _PopValue;
                }

                lclNum += numArgs;

            VAR_ST:

                if (lclNum >= info.compLocalsCount && lclNum != lvaArg0Var)
                {
                    BADCODE("Bad IL");
                }

            VAR_ST_VALID:

                /* if it is a struct store, make certain we don't overflow the buffer */
                assert(lclTyp != TYP_STRUCT || lvaLclStackHomeSize(lclNum) >= info.compCompHnd->getClassSize(clsHnd));

                if (lvaTable[lclNum].lvNormalizeOnLoad())
                {
                    lclTyp = lvaGetRealType(lclNum);
                }
                else
                {
                    lclTyp = lvaGetActualType(lclNum);
                }

            _PopValue:
                /* Pop the value being assigned */

                {
                    StackEntry se = impPopStack();
                    op1           = se.val;
                    tiRetVal      = se.seTypeInfo;
                }

                // Note this will downcast TYP_I_IMPL into a 32-bit Int on 64 bit (for x86 JIT compatibility).
                op1 = impImplicitIorI4Cast(op1, lclTyp);
                op1 = impImplicitR4orR8Cast(op1, lclTyp);

                // We had better assign it a value of the correct type
                assertImp(genActualType(lclTyp) == genActualType(op1->gtType) ||
                          (genActualType(lclTyp) == TYP_I_IMPL && op1->OperIs(GT_LCL_ADDR)) ||
                          (genActualType(lclTyp) == TYP_I_IMPL && (op1->TypeIs(TYP_BYREF) || op1->TypeIs(TYP_REF))) ||
                          (genActualType(op1->gtType) == TYP_I_IMPL && lclTyp == TYP_BYREF) ||
                          (varTypeIsFloating(lclTyp) && varTypeIsFloating(op1->TypeGet())) ||
                          ((genActualType(lclTyp) == TYP_BYREF) && genActualType(op1->TypeGet()) == TYP_REF));

                // If op1 is "&var" then its type is the transient "*" and it can
                // be used either as BYREF or TYP_I_IMPL.
                if (genActualType(lclTyp) == TYP_I_IMPL)
                {
                    impBashVarAddrsToI(op1);
                }

                // If this is a local and the local is a ref type, see
                // if we can improve type information based on the
                // value being assigned.
                if (isLocal && (lclTyp == TYP_REF))
                {
                    // We should have seen a stloc in our IL prescan.
                    assert(lvaTable[lclNum].lvHasILStoreOp);

                    // Is there just one place this local is defined?
                    const bool isSingleDefLocal = lvaTable[lclNum].lvSingleDef;

                    // Conservative check that there is just one
                    // definition that reaches this store.
                    const bool hasSingleReachingDef = (block->bbStackDepthOnEntry() == 0);

                    if (isSingleDefLocal && hasSingleReachingDef)
                    {
                        lvaUpdateClass(lclNum, op1, tiRetVal.GetClassHandleForObjRef());
                    }

                    // If we see a local being assigned the result of a GDV-inlineable
                    // GetEnumerator call, keep track of both the local and the call.
                    //
                    if (op1->OperIs(GT_RET_EXPR))
                    {
                        JITDUMP(".... checking for GDV returning IEnumerator<T>...\n");

                        bool                 isEnumeratorT = false;
                        GenTreeCall* const   call          = op1->AsRetExpr()->gtInlineCandidate;
                        bool                 isExact       = false;
                        bool                 isNonNull     = false;
                        CORINFO_CLASS_HANDLE retCls        = gtGetClassHandle(call, &isExact, &isNonNull);

                        if ((retCls == NO_CLASS_HANDLE) && call->IsGuardedDevirtualizationCandidate())
                        {
                            // Just check one of the GDV candidates (all should have the same original method handle)
                            //
                            InlineCandidateInfo* const inlineInfo = call->GetGDVCandidateInfo(0);
                            CORINFO_SIG_INFO           sig;
                            info.compCompHnd->getMethodSig(inlineInfo->originalMethodHandle, &sig);
                            retCls = sig.retTypeClass;
                        }

                        if ((retCls != NO_CLASS_HANDLE) && info.compCompHnd->isIntrinsicType(retCls))
                        {
                            const char* namespaceName;
                            const char* className = info.compCompHnd->getClassNameFromMetadata(retCls, &namespaceName);

                            if ((strcmp(namespaceName, "System.Collections.Generic") == 0) &&
                                (strcmp(className, "IEnumerator`1") == 0))
                            {
                                isEnumeratorT = true;
                            }
                        }

                        if (isEnumeratorT)
                        {
                            JITDUMP("V%02u value is IEnumerator<T> via GDV\n", lclNum);
                            lvaTable[lclNum].lvIsEnumerator = true;
                            JITDUMP("Flagging [%06u] for enumerator cloning via V%02u\n", dspTreeID(call), lclNum);
                            getImpEnumeratorGdvLocalMap()->Set(call, lclNum);
                            Metrics.EnumeratorGDV++;
                        }
                    }
                }

                /* Filter out simple stores to itself */

                if (op1->OperIs(GT_LCL_VAR) && lclNum == op1->AsLclVarCommon()->GetLclNum())
                {
                    if (opts.compDbgCode)
                    {
                        op1 = gtNewNothingNode();
                        goto SPILL_APPEND;
                    }
                    else
                    {
                        break;
                    }
                }

                // Stores to pinned locals can have the implicit side effect of "unpinning", so we must spill
                // things that could depend on the pin. TODO-Bug: which can actually be anything, including
                // unpinned unaliased locals, not just side-effecting trees.
                if (lvaTable[lclNum].lvPinned)
                {
                    impSpillSideEffects(false, CHECK_SPILL_ALL DEBUGARG("Spill before store to pinned local"));
                }

                op1 = gtNewStoreLclVarNode(lclNum, op1);

                // TODO-ASG: delete this zero-diff quirk. Requires some forward substitution work.
                op1->gtType = lclTyp;

                if (varTypeIsStruct(lclTyp))
                {
                    op1 = impStoreStruct(op1, CHECK_SPILL_ALL);
                }
                goto SPILL_APPEND;

            case CEE_LDLOCA:
                lclNum = getU2LittleEndian(codeAddr);
                goto LDLOCA;

            case CEE_LDLOCA_S:
                lclNum = getU1LittleEndian(codeAddr);
            LDLOCA:
                JITDUMP(" %u", lclNum);
                if ((soaRefs != nullptr) && (lclNum < info.compMethodInfo->locals.numArgs) && soaRefs[lclNum].IsLogical())
                {
                    BADCODE("Taking the address of a SoA row reference");
                }

                if (compIsForInlining())
                {
                    if (lclNum >= info.compMethodInfo->locals.numArgs)
                    {
                        compInlineResult->NoteFatal(InlineObservation::CALLEE_BAD_LOCAL_NUMBER);
                        return;
                    }

                    // Get the local type
                    lclTyp = impInlineInfo->lclVarInfo[lclNum + impInlineInfo->argCnt].lclTypeInfo;

                    /* Have we allocated a temp for this local? */

                    lclNum = impInlineFetchLocal(lclNum DEBUGARG("Inline ldloca(s) first use temp"));

                    assert(!lvaGetDesc(lclNum)->lvNormalizeOnLoad());
                    op1 = gtNewLclVarAddrNode(lclNum, TYP_BYREF);
                    goto _PUSH_ADRVAR;
                }

                lclNum += numArgs;
                assertImp(lclNum < info.compLocalsCount);
                goto ADRVAR;

            case CEE_LDARGA:
                lclNum = getU2LittleEndian(codeAddr);
                goto LDARGA;

            case CEE_LDARGA_S:
                lclNum = getU1LittleEndian(codeAddr);
            LDARGA:
                if (isSoaBridge)
                {
                    lclNum = physicalOrdinaryArgument(lclNum);
                    if (lclNum == BAD_VAR_NUM)
                        BADCODE("Taking the address of a logical SoA argument");
                }
                JITDUMP(" %u", lclNum);

                if (compIsForInlining())
                {
                    if (lclNum >= impInlineInfo->argCnt)
                    {
                        compInlineResult->NoteFatal(InlineObservation::CALLEE_BAD_ARGUMENT_NUMBER);
                        return;
                    }

                    // In IL, LDARGA(_S) is used to load the byref managed pointer of struct argument,
                    // followed by a ldfld to load the field.

                    op1 = impInlineFetchArg(impInlineInfo->inlArgInfo[lclNum], impInlineInfo->lclVarInfo[lclNum]);
                    if (!op1->OperIs(GT_LCL_VAR))
                    {
                        compInlineResult->NoteFatal(InlineObservation::CALLSITE_LDARGA_NOT_LOCAL_VAR);
                        return;
                    }

                    op1 = gtNewLclAddrNode(op1->AsLclVar()->GetLclNum(), 0, TYP_BYREF);
                    goto _PUSH_ADRVAR;
                }

                if (lclNum >= info.compILargsCount)
                {
                    BADCODE("Bad IL");
                }

                lclNum = compMapILargNum(lclNum); // account for possible hidden param
                assertImp(lclNum < numArgs);

                if (lclNum == info.compThisArg)
                {
                    lclNum = lvaArg0Var;
                }

                goto ADRVAR;

            ADRVAR:
                // Note that this is supposed to create the transient type "*"
                // which may be used as a TYP_I_IMPL. However we catch places
                // where it is used as a TYP_I_IMPL and change the node if needed.
                // Thus we are pessimistic and may report byrefs in the GC info
                // where it was not absolutely needed, but doing otherwise would
                // require careful rethinking of the importer routines which use
                // the IL validity model (e. g. "impGetByRefResultType").
                op1 = gtNewLclVarAddrNode(lclNum, TYP_BYREF);

            _PUSH_ADRVAR:
                assert(op1->IsLclVarAddr());
                impPushOnStack(op1, typeInfo(TYP_BYREF));
                break;

            case CEE_ARGLIST:
            {
                if (!info.compIsVarArgs)
                {
                    BADCODE("arglist in non-vararg method");
                }

                assertImp((info.compMethodInfo->args.callConv & CORINFO_CALLCONV_MASK) == CORINFO_CALLCONV_VARARG);

                // The ARGLIST cookie is a hidden 'last' parameter, we have already
                // adjusted the arg count cos this is like fetching the last param.
                assertImp(numArgs > 0);
                clsHnd = impGetRuntimeArgumentHandle();

                unsigned argListTmp = lvaGrabTemp(false DEBUGARG("arglist tmp"));
                lvaSetStruct(argListTmp, clsHnd, false);

                op1 = gtNewLclVarAddrNode(lvaVarargsHandleArg, TYP_I_IMPL);
                impAppendTree(gtNewStoreLclFldNode(argListTmp, TYP_I_IMPL, 0, op1), CHECK_SPILL_ALL, impCurStmtDI);

                op1      = gtNewLclVarNode(argListTmp, TYP_STRUCT);
                tiRetVal = makeTypeInfo(clsHnd);
                impPushOnStack(op1, tiRetVal);
                break;
            }

            case CEE_ENDFINALLY:

                if (compIsForInlining() && !opts.compInlineMethodsWithEH)
                {
                    assert(!"Shouldn't have exception handlers in the inlinee!");
                    compInlineResult->NoteFatal(InlineObservation::CALLEE_HAS_ENDFINALLY);
                    return;
                }

                if (stackState.esStackDepth > 0)
                {
                    impEvalSideEffects();
                }

                if (info.compXcptnsCount == 0)
                {
                    BADCODE("endfinally outside finally");
                }

                assert(stackState.esStackDepth == 0);

                impNoteBranchOffs();
                break;

            case CEE_ENDFILTER:

                if (compIsForInlining() && !opts.compInlineMethodsWithEH)
                {
                    assert(!"Shouldn't have exception handlers in the inlinee!");
                    compInlineResult->NoteFatal(InlineObservation::CALLEE_HAS_ENDFILTER);
                    return;
                }

                if (!fgPgoSynthesized)
                {
                    // filters are rare
                    block->bbSetRunRarely();
                }

                if (info.compXcptnsCount == 0)
                {
                    BADCODE("endfilter outside filter");
                }

                op1 = impPopStack().val;
                assertImp(op1->TypeIs(TYP_INT));
                if (!bbInFilterILRange(block))
                {
                    BADCODE("EndFilter outside a filter handler");
                }

                /* Mark current bb as end of filter */

                assert(compCurBB->HasFlag(BBF_DONT_REMOVE));
                assert(compCurBB->KindIs(BBJ_EHFILTERRET));

                /* Mark catch handler as successor */

                op1 = gtNewOperNode(GT_RETFILT, op1->TypeGet(), op1);
                if (stackState.esStackDepth != 0)
                {
                    BADCODE("stack must be 1 on end of filter");
                }
                goto APPEND;

            case CEE_RET:
                if (returnsSoaRef && (codeAddr != soaBridgeReturnToken))
                {
                    if (impStackHeight() != 1)
                        BADCODE("Invalid SoA ref bridge return stack");
                    const StackEntry result = impPopStack();
                    if (const SoaRefOperand* row = result.seTypeInfo.GetSoaRefOperand())
                    {
                        CORINFO_CLASS_HANDLE array = info.compMethodInfo->args.retTypeClass;
                        CORINFO_CLASS_HANDLE element = nullptr;
                        if (info.compCompHnd->getChildType(array, &element) != CORINFO_TYPE_VALUECLASS ||
                            element != row->elementClass)
                            BADCODE("Invalid logical SoA ref return type");
                        if (!returnsMixedRef && row->raw != BAD_VAR_NUM)
                            impRequireLogicalSoaRef(row->array);
                        GenTree* index = gtNewLclvNode(compMapILargNum(bridgeOutIndex), TYP_BYREF);
                        impAppendTree(gtNewStoreIndNode(TYP_I_IMPL, index, gtNewLclvNode(row->index, TYP_I_IMPL),
                                                        GTF_IND_TGT_NOT_HEAP), CHECK_SPILL_ALL, impCurStmtDI);
                        if (returnsMixedRef && row->raw != BAD_VAR_NUM)
                        {
                            GenTree* raw = gtNewLclvNode(compMapILargNum(bridgeOutIndex + 1), TYP_BYREF);
                            impAppendTree(gtNewStoreIndNode(TYP_BYREF, raw, gtNewLclvNode(row->raw, TYP_BYREF),
                                                            GTF_IND_TGT_NOT_HEAP), CHECK_SPILL_ALL, impCurStmtDI);
                        }
                        impPushOnStack(gtNewLclvNode(row->array, TYP_REF), makeTypeInfo(CORINFO_TYPE_CLASS, array));
                        goto RET;
                    }
                    GenTree* address = result.val;
                    if (returnsMixedRef && address->TypeIs(TYP_BYREF))
                    {
                        GenTree* outRaw = gtNewLclvNode(compMapILargNum(bridgeOutIndex + 1), TYP_BYREF);
                        impAppendTree(gtNewStoreIndNode(TYP_BYREF, outRaw, address, GTF_IND_TGT_NOT_HEAP),
                                      CHECK_SPILL_ALL, impCurStmtDI);
                        impPushOnStack(gtNewNull(), makeTypeInfo(CORINFO_TYPE_CLASS, info.compMethodInfo->args.retTypeClass));
                        goto RET;
                    }
                    if ((address->gtFlags & GTF_SIDE_EFFECT) != 0)
                        impAppendTree(gtUnusedValNode(address), CHECK_SPILL_ALL, impCurStmtDI);
                    impPushOnStack(gtNewMustThrowException(CORINFO_HELP_THROW_PLATFORM_NOT_SUPPORTED, TYP_REF, nullptr),
                                   typeInfo(TYP_REF));
                }

                prefixFlags &= ~PREFIX_TAILCALL; // ret without call before it
            RET:
                if (!impReturnInstruction(prefixFlags, opcode))
                {
                    return; // abort
                }
                else
                {
                    break;
                }

            case CEE_JMP:

                assert(!compIsForInlining());

                if (IsReadyToRun())
                {
                    // jmp is not supported on ReadyToRun
                    // The call to the delayload method would not be properly set up to put the indirection cell address
                    // in the correct register. See https://github.com/dotnet/runtime/issues/125252
                    implReadyToRunUnsupported();
                }

#ifdef TARGET_WASM
                if (IsNativeAot())
                {
                    // TODO-WASM: Implement jmp. See https://github.com/dotnet/runtime/issues/69919
                    IMPL_LIMITATION("Jmp not supported on WASM");
                }
#endif // TARGET_WASM

                if ((info.compFlags & CORINFO_FLG_SYNCH) || block->hasTryIndex() || block->hasHndIndex())
                {
                    /* CEE_JMP does not make sense in some "protected" regions. */

                    BADCODE("Jmp not allowed in protected region");
                }

                if (opts.IsReversePInvoke())
                {
                    BADCODE("Jmp not allowed in reverse P/Invoke");
                }

                if (stackState.esStackDepth != 0)
                {
                    BADCODE("Stack must be empty after CEE_JMPs");
                }

                if (compIsAsyncVersion())
                {
                    _impResolveToken(CORINFO_TOKENKIND_Await);

                    // Target may not have async variant. These cases would
                    // fail in non-async case too since they are generic.
                    if (resolvedToken.hMethod == NO_METHOD_HANDLE)
                    {
                        BADCODE("Incompatible target for CEE_JMP in async version");
                    }
                }
                else
                {
                    _impResolveToken(CORINFO_TOKENKIND_Method);
                }

                JITDUMP(" %08X", resolvedToken.token);

                /* The signature of the target has to be identical to ours.
                   At least check that argCnt and returnType match */

                eeGetMethodSig(resolvedToken.hMethod, &sig);
                if (sig.numArgs != info.compMethodInfo->args.numArgs ||
                    sig.retType != info.compMethodInfo->args.retType ||
                    sig.callConv != info.compMethodInfo->args.callConv)
                {
                    BADCODE("Incompatible target for CEE_JMPs");
                }

                op1 = new (this, GT_JMP) GenTreeVal(GT_JMP, TYP_VOID, (size_t)resolvedToken.hMethod);

                /* Mark the basic block as being a JUMP instead of RETURN */

                block->SetFlags(BBF_HAS_JMP);

                /* Set this flag to make sure register arguments have a location assigned
                 * even if we don't use them inside the method */

                compJmpOpUsed = true;

                fgNoStructPromotion = true;

                goto APPEND;

            case CEE_LDELEMA:
            {
                assertImp(sz == sizeof(unsigned));

                _impResolveToken(CORINFO_TOKENKIND_Class);

                JITDUMP(" %08X", resolvedToken.token);

                ldelemClsHnd = resolvedToken.hClass;
                lclTyp       = JITtype2varType(info.compCompHnd->asCorInfoType(ldelemClsHnd));

                const unsigned soaFlags = lclTyp == TYP_STRUCT && !IsAot()
                    ? info.compCompHnd->getClassAttribs(ldelemClsHnd) : 0;
                if ((soaFlags & CORINFO_FLG_SOA_PROTOTYPE) != 0)
                {
                    const BYTE* next = codeAddr + sz;
                    if (prefixFlags == 0 && next < codeEndp && *next == CEE_DUP)
                    {
                        // Roslyn can keep the row on the evaluation stack for two consecutive field writes.
                        // Recognize both consumers before emitting any address, and push only real field addresses.
                        auto findFieldStore = [&](const BYTE* rhs, CORINFO_FIELD_INFO* field) -> const BYTE* {
                            if (rhs >= codeEndp ||
                                !((*rhs >= CEE_LDARG_0 && *rhs <= CEE_LDLOC_3) || *rhs == CEE_LDARG_S ||
                                  *rhs == CEE_LDLOC_S))
                            {
                                return nullptr;
                            }
                            const unsigned rhsSize = 1 + opcodeSizes[*rhs];
                            if (static_cast<size_t>(codeEndp - rhs) < rhsSize + 1 + sizeof(mdToken))
                            {
                                return nullptr;
                            }
                            const BYTE* store = rhs + rhsSize;
                            if (*store != CEE_STFLD)
                            {
                                return nullptr;
                            }
                            CORINFO_RESOLVED_TOKEN token;
                            impResolveToken(store + 1, &token, CORINFO_TOKENKIND_Field);
                            eeGetFieldInfo(&token, CORINFO_ACCESS_SET, field);
                            return (field->fieldAccessor == CORINFO_FIELD_INSTANCE &&
                                    field->accessAllowed == CORINFO_ACCESS_ALLOWED &&
                                    (field->fieldFlags & CORINFO_FLG_FIELD_INITCLASS) == 0 &&
                                    info.compCompHnd->getFieldClass(token.hField) == ldelemClsHnd)
                                       ? store
                                       : nullptr;
                        };
                        CORINFO_FIELD_INFO firstField;
                        CORINFO_FIELD_INFO secondField;
                        const BYTE* firstStore = findFieldStore(next + 1, &firstField);
                        const BYTE* secondStore =
                            firstStore == nullptr ? nullptr : findFieldStore(firstStore + 1 + sizeof(mdToken), &secondField);
                        if (secondStore != nullptr)
                        {
                            impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("SoA duplicated row operands"));
                            GenTree* index = impPopStack().val;
                            GenTree* array = impPopStack().val;
                            const var_types indexType = genActualType(index);
                            unsigned arrayTemp = lvaGrabTemp(true DEBUGARG("SoA duplicated row array"));
                            unsigned indexTemp = lvaGrabTemp(true DEBUGARG("SoA duplicated row index"));
                            impStoreToTemp(arrayTemp, array, CHECK_SPILL_ALL);
                            impStoreToTemp(indexTemp, index, CHECK_SPILL_ALL);

                            auto pushFieldAddress = [&](const CORINFO_FIELD_INFO& field) {
                                ClassLayout* layout = nullptr;
                                var_types type = TypeHandleToVarType(field.fieldType, field.structType, &layout);
                                unsigned size = layout == nullptr ? genTypeSize(type) : layout->GetSize();
                                GenTree* address = impSoaFieldAddress(
                                    soaFlags, field.offset, size, gtNewLclvNode(arrayTemp, TYP_REF),
                                    gtNewLclvNode(indexTemp, indexType));
                                impPushOnStack(address, typeInfo(TYP_BYREF));
                            };
                            pushFieldAddress(secondField);
                            pushFieldAddress(firstField);
                            soaStoreToken = firstStore + 1;
                            soaSecondStoreToken = secondStore + 1;
                            sz++; // Replace dup with the two field addresses.
                            break;
                        }
                    }

                    // SoA rows are value types with an exact array element type.
                    // readonly. therefore does not change how we capture the row.
                    const bool canCaptureRow = (prefixFlags & ~PREFIX_READONLY) == 0;
                    if ((soaRefs != nullptr) && canCaptureRow)
                    {
                        unsigned consumed = 0;
                        const unsigned local = GetSoaRefLocalStore(next, codeEndp, &consumed);
                        if ((local < info.compMethodInfo->locals.numArgs) && soaRefs[local].IsLogical())
                        {
                            const SoaRefLocal& ref = soaRefs[local];
                            assert(ref.elementClass == ldelemClsHnd);
                            impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("SoA ref local creation"));
                            GenTree* index = impPopStack().val;
                            GenTree* array = impPopStack().val;
                            unsigned newArray = lvaGrabTemp(true DEBUGARG("SoA ref capture array"));
                            unsigned newIndex = lvaGrabTemp(true DEBUGARG("SoA ref capture index"));
                            impStoreToTemp(newArray, array, CHECK_SPILL_ALL);
                            impStoreToTemp(newIndex, impImplicitIorI4Cast(index, TYP_I_IMPL), CHECK_SPILL_ALL);

                            GenTree* checkedAddress = gtNewArrayIndexAddr(
                                gtNewLclvNode(newArray, TYP_REF), gtNewLclvNode(newIndex, TYP_I_IMPL),
                                TYP_INT, nullptr);
                            impAppendTree(gtUnusedValNode(checkedAddress), CHECK_SPILL_ALL, impCurStmtDI);
                            impStoreToTemp(ref.array, gtNewLclvNode(newArray, TYP_REF), CHECK_SPILL_ALL);
                            impStoreToTemp(ref.index, gtNewLclvNode(newIndex, TYP_I_IMPL), CHECK_SPILL_ALL);
                            if (ref.IsMixed())
                                impStoreToTemp(ref.raw, gtNewZeroConNode(TYP_BYREF), CHECK_SPILL_ALL);
                            sz += consumed;
                            break;
                        }
                    }
                    if (codeEndp - next >= 1 + sizeof(mdToken) && (*next == CEE_LDFLD || *next == CEE_LDFLDA) &&
                        ((*next == CEE_LDFLD) || (prefixFlags & PREFIX_READONLY) == 0))
                    {
                        const bool addressOnly = *next == CEE_LDFLDA;
                        CORINFO_RESOLVED_TOKEN fieldToken;
                        impResolveToken(next + 1, &fieldToken, CORINFO_TOKENKIND_Field);
                        CORINFO_FIELD_INFO field;
                        eeGetFieldInfo(&fieldToken, addressOnly ? CORINFO_ACCESS_ADDRESS : CORINFO_ACCESS_GET, &field);
                        if (field.fieldAccessor == CORINFO_FIELD_INSTANCE &&
                            field.accessAllowed == CORINFO_ACCESS_ALLOWED &&
                            info.compCompHnd->getFieldClass(fieldToken.hField) == ldelemClsHnd)
                        {
                            ClassLayout* layout = nullptr;
                            var_types fieldType = TypeHandleToVarType(field.fieldType, field.structType, &layout);
                            unsigned fieldSize = layout != nullptr ? layout->GetSize() : genTypeSize(fieldType);
                            op1 = impSoaFieldAddress(soaFlags, field.offset, fieldSize);
                            if (!addressOnly)
                            {
                                op1 = fieldType == TYP_STRUCT ? gtNewBlkIndir(layout, op1) : gtNewIndir(fieldType, op1);
                            }
                            impPushOnStack(op1, addressOnly ? typeInfo(TYP_BYREF) : makeTypeInfo(field.fieldType, field.structType));
                            sz += 1 + sizeof(mdToken);
                            break;
                        }
                    }

                    // For a straight-line assignment, compute and check the destination before importing the RHS.
                    // The field address stays on the evaluation stack until the matching stfld.
                    if ((prefixFlags & PREFIX_READONLY) == 0 && next < codeEndp)
                    {
                        const BYTE* store = next;
                        unsigned rhsDepth = 0;
                        while (store < codeEndp)
                        {
                            const OPCODE rhs = static_cast<OPCODE>(*store);
                            if ((rhs >= CEE_LDARG_0 && rhs <= CEE_LDLOC_3) || rhs == CEE_LDARG_S ||
                                rhs == CEE_LDLOC_S || rhs == CEE_LDARGA_S || rhs == CEE_LDLOCA_S ||
                                rhs == CEE_LDSFLD || (rhs >= CEE_LDC_I4_M1 && rhs <= CEE_LDC_R8))
                            {
                                const unsigned size = 1 + opcodeSizes[rhs];
                                if (codeEndp - store < size)
                                    break;
                                store += size;
                                rhsDepth++;
                                continue;
                            }
                            if (rhsDepth >= 2 && rhs >= CEE_ADD && rhs <= CEE_SHR_UN)
                            {
                                store++;
                                rhsDepth--;
                                continue;
                            }
                            if (rhsDepth >= 1 && rhs >= CEE_NEG && rhs <= CEE_CONV_U8)
                            {
                                store++;
                                continue;
                            }
                            if ((rhs == CEE_LDFLD && rhsDepth >= 1) || (rhs == CEE_LDELEMA && rhsDepth >= 2))
                            {
                                if (codeEndp - store < 1 + sizeof(mdToken))
                                    break;
                                store += 1 + sizeof(mdToken);
                                rhsDepth -= rhs == CEE_LDELEMA ? 1 : 0;
                                continue;
                            }
                            if ((rhs == CEE_CALL || rhs == CEE_CALLVIRT || rhs == CEE_NEWOBJ) &&
                                codeEndp - store >= 1 + sizeof(mdToken))
                            {
                                CORINFO_RESOLVED_TOKEN method;
                                impResolveToken(store + 1, &method, CORINFO_TOKENKIND_Method);
                                CORINFO_SIG_INFO sig;
                                info.compCompHnd->getMethodSig(method.hMethod, &sig);
                                const bool constructor = rhs == CEE_NEWOBJ;
                                const unsigned argCount = constructor ? sig.numArgs : sig.totalILArgs();
                                if (sig.isVarArg() || argCount > rhsDepth || (!constructor && sig.retType == CORINFO_TYPE_VOID))
                                    break;
                                store += 1 + sizeof(mdToken);
                                rhsDepth = rhsDepth - argCount + 1;
                                continue;
                            }
                            break;
                        }

                        if (rhsDepth == 1 && codeEndp - store >= 1 + sizeof(mdToken) && *store == CEE_STFLD)
                        {
                            CORINFO_RESOLVED_TOKEN fieldToken;
                            impResolveToken(store + 1, &fieldToken, CORINFO_TOKENKIND_Field);
                            CORINFO_FIELD_INFO field;
                            eeGetFieldInfo(&fieldToken, CORINFO_ACCESS_SET, &field);
                            if (field.fieldAccessor == CORINFO_FIELD_INSTANCE &&
                                field.accessAllowed == CORINFO_ACCESS_ALLOWED &&
                                (field.fieldFlags & CORINFO_FLG_FIELD_INITCLASS) == 0 &&
                                info.compCompHnd->getFieldClass(fieldToken.hField) == ldelemClsHnd)
                            {
                                ClassLayout* layout = nullptr;
                                var_types fieldType = TypeHandleToVarType(field.fieldType, field.structType, &layout);
                                unsigned fieldSize = layout != nullptr ? layout->GetSize() : genTypeSize(fieldType);
                                GenTree* address = impSoaFieldAddress(soaFlags, field.offset, fieldSize);
                                unsigned temp = lvaGrabTemp(true DEBUGARG("SoA store address"));
                                impStoreToTemp(temp, address, CHECK_SPILL_ALL);
                                impPushOnStack(gtNewLclvNode(temp, TYP_BYREF), typeInfo(TYP_BYREF));
                                soaStoreToken = store + 1;
                                break;
                            }
                        }
                    }

                    if (compIsForInlining())
                    {
                        // The standalone importer can lower a SoA row ref local.
                        compInlineResult->NoteFatal(InlineObservation::CALLSITE_COMPILATION_ERROR);
                        return;
                    }
                    impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("SoA ldelema operands"));
                    if (canCaptureRow && !opts.IsOSR())
                    {
                        GenTree* index = impPopStack().val;
                        GenTree* array = impPopStack().val;
                        unsigned arrayTemp = lvaGrabTemp(true DEBUGARG("SoA stack ref array"));
                        unsigned indexTemp = lvaGrabTemp(true DEBUGARG("SoA stack ref index"));
                        impStoreToTemp(arrayTemp, array, CHECK_SPILL_ALL);
                        impStoreToTemp(indexTemp, impImplicitIorI4Cast(index, TYP_I_IMPL), CHECK_SPILL_ALL);
                        GenTree* checkedAddress = gtNewArrayIndexAddr(gtNewLclvNode(arrayTemp, TYP_REF),
                            gtNewLclvNode(indexTemp, TYP_I_IMPL), TYP_INT, nullptr);
                        impAppendTree(gtUnusedValNode(checkedAddress), CHECK_SPILL_ALL, impCurStmtDI);
                        SoaRefOperand* row = new (this, CMK_ImpStack)
                            SoaRefOperand{ldelemClsHnd, arrayTemp, indexTemp, BAD_VAR_NUM};
                        impPushOnStack(gtNewMustThrowException(CORINFO_HELP_THROW_PLATFORM_NOT_SUPPORTED, TYP_BYREF, nullptr),
                                       typeInfo(row));
                        break;
                    }
                    impPopStack(2);
                    op1 = gtNewMustThrowException(CORINFO_HELP_THROW_PLATFORM_NOT_SUPPORTED, TYP_BYREF, nullptr);
                    impPushOnStack(op1, tiRetVal);
                    break;
                }

                // If it's a value class / pointer array, or a readonly access, we don't need a type check.
                // TODO-CQ: adapt "gtCanSkipCovariantStoreCheck" to handle "ldelema"s and call it here to
                // skip using the helper in more cases.
                if ((lclTyp != TYP_REF) || ((prefixFlags & PREFIX_READONLY) != 0))
                {
                    goto ARR_LD;
                }

                // Otherwise we need the full helper function with run-time type check
                GenTree* type = impTokenToHandle(&resolvedToken);
                if (type == nullptr)
                {
                    assert(compDonotInline());
                    return;
                }

                if (opts.OptimizationEnabled() && (gtGetArrayElementClassHandle(impStackTop(1).val) == ldelemClsHnd) &&
                    info.compCompHnd->isExactType(ldelemClsHnd))
                {
                    JITDUMP("\nldelema of T[] with T exact: skipping covariant check\n");
                    goto ARR_LD;
                }

                GenTree* index = impPopStack().val;
                GenTree* arr   = impPopStack().val;

                // The CLI Spec allows an array to be indexed by either an int32 or a native int.
                // The array helper takes a native int for array length.
                // So if we have an int, explicitly extend it to be a native int.
                index = impImplicitIorI4Cast(index, TYP_I_IMPL);
                op1   = gtNewHelperCallNode(CORINFO_HELP_LDELEMA_REF, TYP_BYREF, arr, index, type);
                impPushOnStack(op1, tiRetVal);
            }
            break;

            // ldelem for reference and value types
            case CEE_LDELEM:
                assertImp(sz == sizeof(unsigned));

                _impResolveToken(CORINFO_TOKENKIND_Class);

                JITDUMP(" %08X", resolvedToken.token);

                ldelemClsHnd = resolvedToken.hClass;
                lclTyp       = TypeHandleToVarType(ldelemClsHnd);
                tiRetVal     = makeTypeInfo(ldelemClsHnd);
                if (lclTyp == TYP_STRUCT && !IsAot())
                {
                    unsigned flags = info.compCompHnd->getClassAttribs(ldelemClsHnd);
                    if ((flags & CORINFO_FLG_SOA_PROTOTYPE) != 0)
                    {
                        impPushOnStack(impSoaArrayAccess(ldelemClsHnd, flags, false), tiRetVal);
                        break;
                    }
                }
                goto ARR_LD;

            case CEE_LDELEM_I1:
                lclTyp = TYP_BYTE;
                goto ARR_LD;
            case CEE_LDELEM_I2:
                lclTyp = TYP_SHORT;
                goto ARR_LD;
            case CEE_LDELEM_I:
                lclTyp = TYP_I_IMPL;
                goto ARR_LD;
            case CEE_LDELEM_U4:
                lclTyp = TYP_INT;
                goto ARR_LD;
            case CEE_LDELEM_I4:
                lclTyp = TYP_INT;
                goto ARR_LD;
            case CEE_LDELEM_I8:
                lclTyp = TYP_LONG;
                goto ARR_LD;
            case CEE_LDELEM_REF:
                lclTyp = TYP_REF;
                goto ARR_LD;
            case CEE_LDELEM_R4:
                lclTyp = TYP_FLOAT;
                goto ARR_LD;
            case CEE_LDELEM_R8:
                lclTyp = TYP_DOUBLE;
                goto ARR_LD;
            case CEE_LDELEM_U1:
                lclTyp = TYP_UBYTE;
                goto ARR_LD;
            case CEE_LDELEM_U2:
                lclTyp = TYP_USHORT;
                goto ARR_LD;

            ARR_LD:

                op2 = impPopStack().val; // index
                op1 = impPopStack().val; // array
                assertImp(op1->TypeIs(TYP_REF));

                // Check for null pointer - in the inliner case we simply abort.
                if (compIsForInlining() && op1->IsIntegralConst(0))
                {
                    compInlineResult->NoteFatal(InlineObservation::CALLEE_HAS_NULL_FOR_LDELEM);
                    return;
                }

                // Mark the block as containing an index expression.

                if (op1->OperIs(GT_LCL_VAR) && op2->OperIs(GT_LCL_VAR, GT_CNS_INT, GT_ADD))
                {
                    optMethodFlags |= OMF_HAS_ARRAYREF;
                }

                op1 = gtNewArrayIndexAddr(op1, op2, lclTyp, ldelemClsHnd);

                if (opcode != CEE_LDELEMA)
                {
                    op1 = gtNewIndexIndir(op1->AsIndexAddr());
                }

                impPushOnStack(op1, tiRetVal);
                break;

            // stelem for reference and value types
            case CEE_STELEM:

                assertImp(sz == sizeof(unsigned));

                _impResolveToken(CORINFO_TOKENKIND_Class);

                JITDUMP(" %08X", resolvedToken.token);

                stelemClsHnd = resolvedToken.hClass;
                lclTyp       = TypeHandleToVarType(stelemClsHnd);

                if (lclTyp == TYP_STRUCT && !IsAot())
                {
                    unsigned flags = info.compCompHnd->getClassAttribs(stelemClsHnd);
                    if ((flags & CORINFO_FLG_SOA_PROTOTYPE) != 0)
                    {
                        impSoaArrayAccess(stelemClsHnd, flags, true);
                        break;
                    }
                }

                if (lclTyp != TYP_REF)
                {
                    goto ARR_ST;
                }
                FALLTHROUGH;

            case CEE_STELEM_REF:
            {
                GenTree* value = impStackTop(0).val;
                GenTree* index = impStackTop(1).val;
                GenTree* array = impStackTop(2).val;

                if (opts.OptimizationEnabled())
                {
                    // Is this a case where we can skip the covariant store check?
                    if (gtCanSkipCovariantStoreCheck(value, array))
                    {
                        lclTyp = TYP_REF;
                        goto ARR_ST;
                    }
                }

                // Else call a helper function to do the store
                impPopStack(3);

                // The CLI Spec allows an array to be indexed by either an int32 or a native int.
                // The array helper takes a native int for array length.
                // So if we have an int, explicitly extend it to be a native int.
                index = impImplicitIorI4Cast(index, TYP_I_IMPL);

                GenTreeCall* call = gtNewHelperCallNode(CORINFO_HELP_ARRADDR_ST, TYP_VOID, array, index, value);
                INDEBUG(call->gtRawILOffset = opcodeOffs);
                impConvertToUserCallAndMarkForInlining(call);
                op1 = call;

                goto SPILL_APPEND;
            }

            case CEE_STELEM_I1:
                lclTyp = TYP_BYTE;
                goto ARR_ST;
            case CEE_STELEM_I2:
                lclTyp = TYP_SHORT;
                goto ARR_ST;
            case CEE_STELEM_I:
                lclTyp = TYP_I_IMPL;
                goto ARR_ST;
            case CEE_STELEM_I4:
                lclTyp = TYP_INT;
                goto ARR_ST;
            case CEE_STELEM_I8:
                lclTyp = TYP_LONG;
                goto ARR_ST;
            case CEE_STELEM_R4:
                lclTyp = TYP_FLOAT;
                goto ARR_ST;
            case CEE_STELEM_R8:
                lclTyp = TYP_DOUBLE;
                goto ARR_ST;

            ARR_ST:
            {
                // The strict order of evaluation is 'array', 'index', 'value', range-check
                // and then store. However, the tree we create does the range-check before
                // evaluating 'value'. So to maintain strict ordering, we spill the stack.
                if ((impStackTop().val->gtFlags & GTF_OBS_EFFECT) != 0)
                {
                    impSpillSideEffects(false,
                                        CHECK_SPILL_ALL DEBUGARG("Strict ordering of exceptions for Array store"));
                }

                // Pull the new value from the stack.
                op2 = impPopStack().val;
                impBashVarAddrsToI(op2);

                // Pull the index value.
                op1 = impPopStack().val;

                // Pull the array address.
                op3 = impPopStack().val;
                assertImp(op3->TypeIs(TYP_REF));

                // Mark the block as containing an index expression
                if (op3->OperIs(GT_LCL_VAR) && op1->OperIs(GT_LCL_VAR, GT_CNS_INT, GT_ADD))
                {
                    optMethodFlags |= OMF_HAS_ARRAYREF;
                }

                // Create the index address node.
                op1 = gtNewArrayIndexAddr(op3, op1, lclTyp, stelemClsHnd);
                op2 = impImplicitR4orR8Cast(op2, lclTyp);

                // Create the store node and append it.
                ClassLayout* layout = (lclTyp == TYP_STRUCT) ? typGetObjLayout(stelemClsHnd) : nullptr;
                op1                 = (lclTyp == TYP_STRUCT) ? gtNewStoreBlkNode(layout, op1, op2)->AsIndir()
                                                             : gtNewStoreIndNode(lclTyp, op1, op2);
                if (varTypeIsStruct(op1))
                {
                    op1 = impStoreStruct(op1, CHECK_SPILL_ALL);
                }
            }
                goto SPILL_APPEND;

            case CEE_ADD:
                oper = GT_ADD;
                goto MATH_OP2;

            case CEE_ADD_OVF:
                uns = false;
                goto ADD_OVF;
            case CEE_ADD_OVF_UN:
                uns = true;
                goto ADD_OVF;

            ADD_OVF:
                ovfl     = true;
                callNode = false;
                oper     = GT_ADD;
                goto MATH_OP2_FLAGS;

            case CEE_SUB:
                oper = GT_SUB;
                goto MATH_OP2;

            case CEE_SUB_OVF:
                uns = false;
                goto SUB_OVF;
            case CEE_SUB_OVF_UN:
                uns = true;
                goto SUB_OVF;

            SUB_OVF:
                ovfl     = true;
                callNode = false;
                oper     = GT_SUB;
                goto MATH_OP2_FLAGS;

            case CEE_MUL:
                oper = GT_MUL;
                goto MATH_MAYBE_CALL_NO_OVF;

            case CEE_MUL_OVF:
                uns = false;
                goto MUL_OVF;
            case CEE_MUL_OVF_UN:
                uns = true;
                goto MUL_OVF;

            MUL_OVF:
                ovfl = true;
                oper = GT_MUL;
                goto MATH_MAYBE_CALL_OVF;

                // Other binary math operations

            case CEE_DIV:
                oper = GT_DIV;
                goto MATH_MAYBE_CALL_NO_OVF;

            case CEE_DIV_UN:
                oper = GT_UDIV;
                goto MATH_MAYBE_CALL_NO_OVF;

            case CEE_REM:
                oper = GT_MOD;
                goto MATH_MAYBE_CALL_NO_OVF;

            case CEE_REM_UN:
                oper = GT_UMOD;
                goto MATH_MAYBE_CALL_NO_OVF;

            MATH_MAYBE_CALL_NO_OVF:
                ovfl = false;
            MATH_MAYBE_CALL_OVF:
                // Morpher has some complex logic about when to turn different
                // typed nodes on different platforms into helper calls. We
                // need to either duplicate that logic here, or just
                // pessimistically make all the nodes large enough to become
                // call nodes.  Since call nodes aren't that much larger and
                // these opcodes are infrequent enough I chose the latter.
                callNode = true;
                goto MATH_OP2_FLAGS;

            case CEE_AND:
                oper = GT_AND;
                goto MATH_OP2;
            case CEE_OR:
                oper = GT_OR;
                goto MATH_OP2;
            case CEE_XOR:
                oper = GT_XOR;
                goto MATH_OP2;

            MATH_OP2: // For default values of 'ovfl' and 'callNode'

                ovfl     = false;
                callNode = false;

            MATH_OP2_FLAGS: // If 'ovfl' and 'callNode' have already been set

                /* Pull two values and push back the result */

                op2 = impPopStack().val;
                op1 = impPopStack().val;

                /* Can't do arithmetic with references */
                assertImp(genActualType(op1->TypeGet()) != TYP_REF && genActualType(op2->TypeGet()) != TYP_REF);

                // Change both to TYP_I_IMPL (impBashVarAddrsToI won't change if its a true byref, only
                // if it is in the stack)
                impBashVarAddrsToI(op1, op2);

                type = impGetByRefResultType(oper, uns, &op1, &op2);

                assert(!ovfl || !varTypeIsFloating(op1->gtType));

                /* Special case: "int+0", "int-0", "int*1", "int/1" */

                if (op2->OperIs(GT_CNS_INT))
                {
                    if ((op2->IsIntegralConst(0) && (oper == GT_ADD || oper == GT_SUB)) ||
                        (op2->IsIntegralConst(1) && (oper == GT_MUL || oper == GT_DIV)))

                    {
                        impPushOnStack(op1, tiRetVal);
                        break;
                    }
                }

                if (callNode)
                {
                    /* These operators can later be transformed into 'GT_CALL' */

                    assert(GenTree::s_gtNodeSizes[GT_CALL] > GenTree::s_gtNodeSizes[GT_MUL]);
#ifndef TARGET_ARM
                    assert(GenTree::s_gtNodeSizes[GT_CALL] > GenTree::s_gtNodeSizes[GT_DIV]);
                    assert(GenTree::s_gtNodeSizes[GT_CALL] > GenTree::s_gtNodeSizes[GT_UDIV]);
                    assert(GenTree::s_gtNodeSizes[GT_CALL] > GenTree::s_gtNodeSizes[GT_MOD]);
                    assert(GenTree::s_gtNodeSizes[GT_CALL] > GenTree::s_gtNodeSizes[GT_UMOD]);
#endif
                    // It's tempting to use LargeOpOpcode() here, but this logic is *not* saying
                    // that we'll need to transform into a general large node, but rather specifically
                    // to a call: by doing it this way, things keep working if there are multiple sizes,
                    // and a CALL is no longer the largest.
                    // That said, as of now it *is* a large node, so we'll do this with an assert rather
                    // than an "if".
                    assert(GenTree::s_gtNodeSizes[GT_CALL] == TREE_NODE_SZ_LARGE);
                    op1 = new (this, GT_CALL) GenTreeOp(oper, type, op1, op2 DEBUGARG(/*largeNode*/ true));
                }
                else
                {
                    op1 = gtNewOperNode(oper, type, op1, op2);
                }

                /* Special case: integer/long division may throw an exception */

                if (varTypeIsIntegral(op1->TypeGet()) && op1->OperMayThrow(this))
                {
                    op1->gtFlags |= GTF_EXCEPT;
                }

                if (ovfl)
                {
                    assert(oper == GT_ADD || oper == GT_SUB || oper == GT_MUL);
                    if (ovflType != TYP_UNKNOWN)
                    {
                        op1->gtType = ovflType;
                    }
                    op1->gtFlags |= (GTF_EXCEPT | GTF_OVERFLOW);
                    if (uns)
                    {
                        op1->SetUnsigned();
                    }
                }

                // Fold result, if possible.
                op1 = gtFoldExpr(op1);

                impPushOnStack(op1, tiRetVal);
                break;

            case CEE_SHL:
                oper = GT_LSH;
                goto CEE_SH_OP2;

            case CEE_SHR:
                oper = GT_RSH;
                goto CEE_SH_OP2;
            case CEE_SHR_UN:
                oper = GT_RSZ;
                goto CEE_SH_OP2;

            CEE_SH_OP2:
                op2 = impPopStack().val;
                op1 = impPopStack().val; // operand to be shifted
                impBashVarAddrsToI(op1, op2);

                type = genActualType(op1->TypeGet());
                op1  = gtNewOperNode(oper, type, op1, op2);
                if (op1->OperRequiresCallFlag(this))
                {
                    op1->gtFlags |= GTF_CALL;
                }

                // Fold result, if possible.
                op1 = gtFoldExpr(op1);

                impPushOnStack(op1, tiRetVal);
                break;

            case CEE_NOT:
                op1 = impPopStack().val;
                impBashVarAddrsToI(op1, nullptr);

                type = genActualType(op1->TypeGet());
                op1  = gtNewOperNode(GT_NOT, type, op1);

                // Fold result, if possible.
                op1 = gtFoldExpr(op1);

                impPushOnStack(op1, tiRetVal);
                break;

            case CEE_CKFINITE:
                op1  = impPopStack().val;
                type = op1->TypeGet();
                op1  = gtNewOperNode(GT_CKFINITE, type, op1);
                op1->gtFlags |= GTF_EXCEPT;

                impPushOnStack(op1, tiRetVal);
                break;

            case CEE_LEAVE:

                val     = getI4LittleEndian(codeAddr); // jump distance
                jmpAddr = (IL_OFFSET)((codeAddr - info.compCode + sizeof(int32_t)) + val);
                goto LEAVE;

            case CEE_LEAVE_S:
                val     = getI1LittleEndian(codeAddr); // jump distance
                jmpAddr = (IL_OFFSET)((codeAddr - info.compCode + sizeof(int8_t)) + val);

            LEAVE:

                if (compIsForInlining() && !opts.compInlineMethodsWithEH)
                {
                    compInlineResult->NoteFatal(InlineObservation::CALLEE_HAS_LEAVE);
                    return;
                }

                JITDUMP(" %04X", jmpAddr);
                if (!block->KindIs(BBJ_LEAVE))
                {
                    impResetLeaveBlock(block, jmpAddr);
                }

                assert(jmpAddr == block->GetTarget()->bbCodeOffs);
                impImportLeave(block);
                impNoteBranchOffs();

                break;

            case CEE_BR:
            case CEE_BR_S:
                jmpDist = (sz == 1) ? getI1LittleEndian(codeAddr) : getI4LittleEndian(codeAddr);

                if ((jmpDist == 0) && opts.DoEarlyBlockMerging())
                {
                    break; /* NOP */
                }

                impNoteBranchOffs();
                break;

            case CEE_BRTRUE:
            case CEE_BRTRUE_S:
            case CEE_BRFALSE:
            case CEE_BRFALSE_S:

                /* Pop the comparand (now there's a neat term) from the stack */
                {
                    const StackEntry entry = impPopStack();
                    if (const SoaRefOperand* row = entry.seTypeInfo.GetSoaRefOperand())
                    {
                        GenTree* array = gtNewLclvNode(row->array, TYP_REF);
                        op1 = gtNewOperNode(GT_NE, TYP_INT, array, gtNewNull());
                        if (row->raw != BAD_VAR_NUM)
                        {
                            GenTree* raw = gtNewLclvNode(row->raw, TYP_BYREF);
                            GenTree* rawNonNull = gtNewOperNode(GT_NE, TYP_INT, raw, gtNewZeroConNode(TYP_BYREF));
                            op1 = gtNewOperNode(GT_OR, TYP_INT, op1, rawNonNull);
                        }
                    }
                    else
                        op1 = gtFoldExpr(entry.val);
                }

                type = op1->TypeGet();

                // Per Ecma-355, brfalse and brtrue are only specified for nint, ref, and byref.
                //
                // We've historically been a bit more permissive, so here we allow
                // any type that gtNewZeroConNode can handle.
                if (!varTypeIsArithmetic(type) && !varTypeIsGC(type))
                {
                    BADCODE("invalid type for brtrue/brfalse");
                }

                if (opts.OptimizationEnabled())
                {
                    // We may have already modified `block`'s jump kind, if this is a re-importation.
                    //
                    bool jumpToNextOptimization = false;
                    if (block->KindIs(BBJ_COND) && block->TrueEdgeIs(block->GetFalseEdge()))
                    {
                        JITDUMP(FMT_BB " always branches to " FMT_BB ", changing to BBJ_ALWAYS\n", block->bbNum,
                                block->GetFalseTarget()->bbNum);
                        fgRemoveRefPred(block->GetFalseEdge());
                        block->SetKindAndTargetEdge(BBJ_ALWAYS, block->GetTrueEdge());

                        jumpToNextOptimization = true;
                    }
                    else if (block->KindIs(BBJ_ALWAYS) && block->JumpsToNext())
                    {
                        jumpToNextOptimization = true;
                    }

                    if (jumpToNextOptimization)
                    {
                        if (op1->gtFlags & GTF_GLOB_EFFECT)
                        {
                            op1 = gtUnusedValNode(op1);
                            goto SPILL_APPEND;
                        }
                        else
                        {
                            break;
                        }
                    }
                }

                if (op1->OperIsCompare())
                {
                    if (opcode == CEE_BRFALSE || opcode == CEE_BRFALSE_S)
                    {
                        // Flip the sense of the compare

                        op1 = gtReverseCond(op1);
                    }
                }
                else
                {
                    // We'll compare against an equally-sized integer 0
                    // For small types, we always compare against int
                    op2 = gtNewZeroConNode(genActualType(op1->gtType));

                    // Create the comparison operator and try to fold it
                    oper = (opcode == CEE_BRTRUE || opcode == CEE_BRTRUE_S) ? GT_NE : GT_EQ;
                    op1  = gtNewOperNode(oper, TYP_INT, op1, op2);
                }

                // fall through

            COND_JUMP:
            {
                /* Fold comparison if we can */

                op1 = gtFoldExpr(op1);

                /* Try to fold the really simple cases like 'iconst *, ifne/ifeq'*/
                /* Don't make any blocks unreachable in import only mode */

                GenTree* effectiveOp1 = op1->gtEffectiveVal();

                if (effectiveOp1->OperIs(GT_CNS_INT))
                {
                    /* gtFoldExpr() should prevent this as we don't want to make any blocks
                       unreachable under compDbgCode */
                    assert(!opts.compDbgCode);

                    // BBJ_COND: normal case
                    // BBJ_ALWAYS: this can happen if we are reimporting the block for the second time
                    assertImp(block->KindIs(BBJ_COND, BBJ_ALWAYS)); // normal case

                    if (block->KindIs(BBJ_COND))
                    {
                        bool const      isCondTrue   = effectiveOp1->AsIntCon()->IconValue() != 0;
                        FlowEdge* const removedEdge  = isCondTrue ? block->GetFalseEdge() : block->GetTrueEdge();
                        FlowEdge* const retainedEdge = isCondTrue ? block->GetTrueEdge() : block->GetFalseEdge();

                        JITDUMP("\nThe conditional jump becomes an unconditional jump to " FMT_BB "\n",
                                retainedEdge->getDestinationBlock()->bbNum);

                        fgRemoveRefPred(removedEdge);
                        block->SetKindAndTargetEdge(BBJ_ALWAYS, retainedEdge);
                        Metrics.ImporterBranchFold++;
                        fgRepairProfileCondToUncond(block, retainedEdge, removedEdge,
                                                    &Metrics.ProfileInconsistentImporterBranchFold);
                    }

                    if (!op1->OperIs(GT_CNS_INT))
                    {
                        // Ensure we spill any side effects and don't drop them
                        op1 = gtUnusedValNode(op1);
                        goto SPILL_APPEND;
                    }
                    break;
                }

                op1 = gtNewOperNode(GT_JTRUE, TYP_VOID, op1);

                /* GT_JTRUE is handled specially for non-empty stacks. See 'addStmt'
                   in impImportBlock(block). For correct line numbers, spill stack. */

                if (opts.compDbgCode && impCurStmtDI.IsValid())
                {
                    impSpillStackEnsure(true);
                }

                goto SPILL_APPEND;
            }

            case CEE_CEQ:
                oper = GT_EQ;
                uns  = false;
                goto CMP_2_OPs;
            case CEE_CGT_UN:
                oper = GT_GT;
                uns  = true;
                goto CMP_2_OPs;
            case CEE_CGT:
                oper = GT_GT;
                uns  = false;
                goto CMP_2_OPs;
            case CEE_CLT_UN:
                oper = GT_LT;
                uns  = true;
                goto CMP_2_OPs;
            case CEE_CLT:
                oper = GT_LT;
                uns  = false;
                goto CMP_2_OPs;

            CMP_2_OPs:
                op2 = impPopStack().val;
                op1 = impPopStack().val;

                // Recognize the IL idiom of CGT_UN(op1, 0) and normalize
                // it so that downstream optimizations don't have to.
                if ((opcode == CEE_CGT_UN) && op2->IsIntegralConst(0))
                {
                    oper = GT_NE;
                    uns  = false;
                }

#ifdef TARGET_64BIT
                if (varTypeIsI(op1) && genActualTypeIsInt(op2))
                {
                    op2 = impImplicitIorI4Cast(op2, TYP_I_IMPL);
                }
                else if (varTypeIsI(op2) && genActualTypeIsInt(op1))
                {
                    op1 = impImplicitIorI4Cast(op1, TYP_I_IMPL);
                }
#endif // TARGET_64BIT

                assertImp(genActualType(op1) == genActualType(op2) || (varTypeIsI(op1) && varTypeIsI(op2)) ||
                          (varTypeIsFloating(op1) && varTypeIsFloating(op2)));

                if ((op1->TypeGet() != op2->TypeGet()) && varTypeIsFloating(op1))
                {
                    op1 = impImplicitR4orR8Cast(op1, TYP_DOUBLE);
                    op2 = impImplicitR4orR8Cast(op2, TYP_DOUBLE);
                }

                // Create the comparison node.
                op1 = gtNewOperNode(oper, TYP_INT, op1, op2);

                // TODO: setting both flags when only one is appropriate.
                if (uns)
                {
                    op1->gtFlags |= GTF_RELOP_NAN_UN;
                    op1->SetUnsigned();
                }

                // Fold result, if possible.
                op1 = gtFoldExpr(op1);

                impPushOnStack(op1, tiRetVal);
                break;

            case CEE_BEQ_S:
            case CEE_BEQ:
                oper = GT_EQ;
                goto CMP_2_OPs_AND_BR;

            case CEE_BGE_S:
            case CEE_BGE:
                oper = GT_GE;
                goto CMP_2_OPs_AND_BR;

            case CEE_BGE_UN_S:
            case CEE_BGE_UN:
                oper = GT_GE;
                goto CMP_2_OPs_AND_BR_UN;

            case CEE_BGT_S:
            case CEE_BGT:
                oper = GT_GT;
                goto CMP_2_OPs_AND_BR;

            case CEE_BGT_UN_S:
            case CEE_BGT_UN:
                oper = GT_GT;
                goto CMP_2_OPs_AND_BR_UN;

            case CEE_BLE_S:
            case CEE_BLE:
                oper = GT_LE;
                goto CMP_2_OPs_AND_BR;

            case CEE_BLE_UN_S:
            case CEE_BLE_UN:
                oper = GT_LE;
                goto CMP_2_OPs_AND_BR_UN;

            case CEE_BLT_S:
            case CEE_BLT:
                oper = GT_LT;
                goto CMP_2_OPs_AND_BR;

            case CEE_BLT_UN_S:
            case CEE_BLT_UN:
                oper = GT_LT;
                goto CMP_2_OPs_AND_BR_UN;

            case CEE_BNE_UN_S:
            case CEE_BNE_UN:
                oper = GT_NE;
                goto CMP_2_OPs_AND_BR_UN;

            CMP_2_OPs_AND_BR_UN:
                uns       = true;
                unordered = true;
                goto CMP_2_OPs_AND_BR_ALL;
            CMP_2_OPs_AND_BR:
                uns       = false;
                unordered = false;
                goto CMP_2_OPs_AND_BR_ALL;
            CMP_2_OPs_AND_BR_ALL:
                /* Pull two values */
                op2 = impPopStack().val;
                op1 = impPopStack().val;

#ifdef TARGET_64BIT
                // TODO-Review: this differs in the extending behavior from plain relop import. Why?
                if (op1->TypeIs(TYP_I_IMPL) && genActualTypeIsInt(op2))
                {
                    op2 = impImplicitIorI4Cast(op2, TYP_I_IMPL, uns);
                }
                else if (op2->TypeIs(TYP_I_IMPL) && genActualTypeIsInt(op1))
                {
                    op1 = impImplicitIorI4Cast(op1, TYP_I_IMPL, uns);
                }
#endif // TARGET_64BIT

                assertImp((genActualType(op1) == genActualType(op2)) || (varTypeIsI(op1) && varTypeIsI(op2)) ||
                          (varTypeIsFloating(op1) && varTypeIsFloating(op2)));

                if (opts.OptimizationEnabled())
                {
                    // We may have already modified `block`'s jump kind, if this is a re-importation.
                    //
                    bool jumpToNextOptimization = false;
                    if (block->KindIs(BBJ_COND) && block->TrueEdgeIs(block->GetFalseEdge()))
                    {
                        JITDUMP(FMT_BB " always branches to " FMT_BB ", changing to BBJ_ALWAYS\n", block->bbNum,
                                block->GetFalseTarget()->bbNum);
                        fgRemoveRefPred(block->GetFalseEdge());
                        block->SetKindAndTargetEdge(BBJ_ALWAYS, block->GetTrueEdge());

                        jumpToNextOptimization = true;
                    }
                    else if (block->KindIs(BBJ_ALWAYS) && block->JumpsToNext())
                    {
                        jumpToNextOptimization = true;
                    }

                    if (jumpToNextOptimization)
                    {
                        if (op1->gtFlags & GTF_GLOB_EFFECT)
                        {
                            impSpillSideEffects(false, CHECK_SPILL_ALL DEBUGARG(
                                                           "Branch to next Optimization, op1 side effect"));
                            impAppendTree(gtUnusedValNode(op1), CHECK_SPILL_NONE, impCurStmtDI);
                        }
                        if (op2->gtFlags & GTF_GLOB_EFFECT)
                        {
                            impSpillSideEffects(false, CHECK_SPILL_ALL DEBUGARG(
                                                           "Branch to next Optimization, op2 side effect"));
                            impAppendTree(gtUnusedValNode(op2), CHECK_SPILL_NONE, impCurStmtDI);
                        }

#ifdef DEBUG
                        if ((op1->gtFlags | op2->gtFlags) & GTF_GLOB_EFFECT)
                        {
                            impNoteLastILoffs();
                        }
#endif
                        break;
                    }
                }

                // We can generate an compare of different sized floating point op1 and op2.
                // We insert a cast to double.
                //
                if ((op1->TypeGet() != op2->TypeGet()) && varTypeIsFloating(op1))
                {
                    op1 = impImplicitR4orR8Cast(op1, TYP_DOUBLE);
                    op2 = impImplicitR4orR8Cast(op2, TYP_DOUBLE);
                }

                // Create and append the operator.
                op1 = gtNewOperNode(oper, TYP_INT, op1, op2);

                if (uns)
                {
                    op1->SetUnsigned();
                }

                if (unordered)
                {
                    op1->gtFlags |= GTF_RELOP_NAN_UN;
                }
                goto COND_JUMP;

            case CEE_SWITCH:
                /* Pop the switch value off the stack */
                op1 = gtFoldExpr(impPopStack().val);
                assertImp(genActualTypeIsIntOrI(op1->TypeGet()));

                // Fold Switch for GT_CNS_INT
                if (opts.OptimizationEnabled() && op1->OperIs(GT_CNS_INT))
                {
                    // Find the jump target
                    size_t     switchVal = (size_t)op1->AsIntCon()->IconValue();
                    unsigned   jumpCnt   = block->GetSwitchTargets()->GetCaseCount();
                    FlowEdge** jumpTab   = block->GetSwitchTargets()->GetCases();
                    bool       foundVal  = false;
                    Metrics.ImporterSwitchFold++;

                    for (unsigned val = 0; val < jumpCnt; val++, jumpTab++)
                    {
                        FlowEdge* curEdge = *jumpTab;

                        assert(curEdge->getDestinationBlock()->countOfInEdges() > 0);

                        // If val matches switchVal or we are at the last entry and
                        // we never found the switch value then set the new jump dest

                        if ((val == switchVal) || (!foundVal && (val == jumpCnt - 1)))
                        {
                            // transform the basic block into a BBJ_ALWAYS
                            block->SetKindAndTargetEdge(BBJ_ALWAYS, curEdge);
                            foundVal = true;
                        }
                        else
                        {
                            // Remove 'curEdge'
                            fgRemoveRefPred(curEdge);
                        }
                    }

                    assert(foundVal);
                    JITDUMP("\nSwitch folded at " FMT_BB "\n", block->bbNum);
                    JITDUMP(FMT_BB " becomes a %s", block->bbNum, "BBJ_ALWAYS");
                    JITDUMP(" to " FMT_BB, block->GetTarget()->bbNum);
                    JITDUMP("\n");

                    if (block->hasProfileWeight())
                    {
                        // We are unlikely to be able to repair the profile.
                        // For now we don't even try.
                        //
                        JITDUMP("Profile data could not be locally repaired. Data %s inconsistent.\n",
                                fgPgoConsistent ? "is now" : "was already");

                        if (fgPgoConsistent)
                        {
                            Metrics.ProfileInconsistentImporterSwitchFold++;
                            fgPgoConsistent = false;
                        }
                    }

                    // Create a NOP node
                    op1 = gtNewNothingNode();
                }
                else
                {
                    // We can create a switch node

                    op1 = gtNewOperNode(GT_SWITCH, TYP_VOID, op1);
                }

                val = (int)getU4LittleEndian(codeAddr);
                codeAddr += 4 + val * 4; // skip over the switch-table

                goto SPILL_APPEND;

                /************************** Casting OPCODES ***************************/

            case CEE_CONV_OVF_I1:
                lclTyp = TYP_BYTE;
                goto CONV_OVF;
            case CEE_CONV_OVF_I2:
                lclTyp = TYP_SHORT;
                goto CONV_OVF;
            case CEE_CONV_OVF_I:
                lclTyp = TYP_I_IMPL;
                goto CONV_OVF;
            case CEE_CONV_OVF_I4:
                lclTyp = TYP_INT;
                goto CONV_OVF;
            case CEE_CONV_OVF_I8:
                lclTyp = TYP_LONG;
                goto CONV_OVF;

            case CEE_CONV_OVF_U1:
                lclTyp = TYP_UBYTE;
                goto CONV_OVF;
            case CEE_CONV_OVF_U2:
                lclTyp = TYP_USHORT;
                goto CONV_OVF;
            case CEE_CONV_OVF_U:
                lclTyp = TYP_U_IMPL;
                goto CONV_OVF;
            case CEE_CONV_OVF_U4:
                lclTyp = TYP_UINT;
                goto CONV_OVF;
            case CEE_CONV_OVF_U8:
                lclTyp = TYP_ULONG;
                goto CONV_OVF;

            case CEE_CONV_OVF_I1_UN:
                lclTyp = TYP_BYTE;
                goto CONV_OVF_UN;
            case CEE_CONV_OVF_I2_UN:
                lclTyp = TYP_SHORT;
                goto CONV_OVF_UN;
            case CEE_CONV_OVF_I_UN:
                lclTyp = TYP_I_IMPL;
                goto CONV_OVF_UN;
            case CEE_CONV_OVF_I4_UN:
                lclTyp = TYP_INT;
                goto CONV_OVF_UN;
            case CEE_CONV_OVF_I8_UN:
                lclTyp = TYP_LONG;
                goto CONV_OVF_UN;

            case CEE_CONV_OVF_U1_UN:
                lclTyp = TYP_UBYTE;
                goto CONV_OVF_UN;
            case CEE_CONV_OVF_U2_UN:
                lclTyp = TYP_USHORT;
                goto CONV_OVF_UN;
            case CEE_CONV_OVF_U_UN:
                lclTyp = TYP_U_IMPL;
                goto CONV_OVF_UN;
            case CEE_CONV_OVF_U4_UN:
                lclTyp = TYP_UINT;
                goto CONV_OVF_UN;
            case CEE_CONV_OVF_U8_UN:
                lclTyp = TYP_ULONG;
                goto CONV_OVF_UN;

            CONV_OVF_UN:
                uns = true;
                goto CONV_OVF_COMMON;
            CONV_OVF:
                uns = false;
                goto CONV_OVF_COMMON;

            CONV_OVF_COMMON:
                ovfl = true;
                goto _CONV;

            case CEE_CONV_I1:
                lclTyp = TYP_BYTE;
                goto CONV;
            case CEE_CONV_I2:
                lclTyp = TYP_SHORT;
                goto CONV;
            case CEE_CONV_I:
                lclTyp = TYP_I_IMPL;
                goto CONV;
            case CEE_CONV_I4:
                lclTyp = TYP_INT;
                goto CONV;
            case CEE_CONV_I8:
                lclTyp = TYP_LONG;
                goto CONV;

            case CEE_CONV_U1:
                lclTyp = TYP_UBYTE;
                goto CONV;
            case CEE_CONV_U2:
                lclTyp = TYP_USHORT;
                goto CONV;
#if (REGSIZE_BYTES == 8)
            case CEE_CONV_U:
                lclTyp = TYP_U_IMPL;
                goto CONV_UN;
#else
            case CEE_CONV_U:
                lclTyp = TYP_U_IMPL;
                goto CONV;
#endif
            case CEE_CONV_U4:
                lclTyp = TYP_UINT;
                goto CONV;
            case CEE_CONV_U8:
                lclTyp = TYP_ULONG;
                goto CONV_UN;

            case CEE_CONV_R4:
                lclTyp = TYP_FLOAT;
                goto CONV;
            case CEE_CONV_R8:
                lclTyp = TYP_DOUBLE;
                goto CONV;

            case CEE_CONV_R_UN:
                // Because there is no IL instruction conv.r4.un, compilers consistently
                // emit conv.r.un followed immediately by conv.r4 for unsigned->float casts.
                // We recognize this pattern and create the intended cast.
                // Otherwise, conv.r.un is treated as a cast to double.
                lclTyp = ((OPCODE)getU1LittleEndian(codeAddr) == CEE_CONV_R4) ? TYP_FLOAT : TYP_DOUBLE;
                goto CONV_UN;

            CONV_UN:
                uns  = true;
                ovfl = false;
                goto _CONV;

            CONV:
                uns  = false;
                ovfl = false;
                goto _CONV;

            _CONV:
                op1      = impPopStack().val;
                callNode = fgCastRequiresHelper(op1->TypeGet(), lclTyp, ovfl);

                impBashVarAddrsToI(op1);

                // Casts from floating point types must not have GTF_UNSIGNED set.
                if (varTypeIsFloating(op1))
                {
                    uns = false;
                }

                // At this point uns, ovf, callNode are all set.

                if (varTypeIsSmall(lclTyp) && !ovfl && op1->TypeIs(TYP_INT) && op1->OperIs(GT_AND))
                {
                    op2 = op1->AsOp()->gtOp2;

                    if (op2->OperIs(GT_CNS_INT))
                    {
                        ssize_t ival = op2->AsIntCon()->IconValue();
                        ssize_t mask, umask;

                        switch (lclTyp)
                        {
                            case TYP_BYTE:
                            case TYP_UBYTE:
                                mask  = 0x00FF;
                                umask = 0x007F;
                                break;
                            case TYP_USHORT:
                            case TYP_SHORT:
                                mask  = 0xFFFF;
                                umask = 0x7FFF;
                                break;

                            default:
                                assert(!"unexpected type");
                                return;
                        }

                        if (((ival & umask) == ival) || ((ival & mask) == ival && uns))
                        {
                            /* Toss the cast, it's a waste of time */

                            impPushOnStack(op1, tiRetVal);
                            break;
                        }
                        else if (ival == mask)
                        {
                            /* Toss the masking, it's a waste of time, since
                               we sign-extend from the small value anyways */

                            op1 = op1->AsOp()->gtOp1;
                        }
                    }
                }

                /*  The 'op2' sub-operand of a cast is the 'real' type number,
                    since the result of a cast to one of the 'small' integer
                    types is an integer.
                 */

                type = genActualType(lclTyp);

                // If this is a no-op cast, just use op1.
                if (!ovfl && (type == op1->TypeGet()) && (genTypeSize(type) == genTypeSize(lclTyp)))
                {
                    // Nothing needs to change
                }
                // Work is evidently required, add cast node
                else
                {
                    if (callNode)
                    {
                        op1 = gtNewCastNodeL(type, op1, uns, lclTyp);
                    }
                    else
                    {
                        op1 = gtNewCastNode(type, op1, uns, lclTyp);
                    }

                    if (ovfl)
                    {
                        op1->gtFlags |= (GTF_OVERFLOW | GTF_EXCEPT);
                    }

                    if (op1->gtGetOp1()->OperIsConst())
                    {
                        // Try and fold the introduced cast
                        op1 = gtFoldExprConst(op1);
                    }
                }

                impPushOnStack(op1, tiRetVal);
                break;

            case CEE_NEG:
                op1 = impPopStack().val;
                impBashVarAddrsToI(op1, nullptr);
                op1 = gtNewOperNode(GT_NEG, genActualType(op1->gtType), op1);

                // Fold result, if possible.
                op1 = gtFoldExpr(op1);

                impPushOnStack(op1, tiRetVal);
                break;

            case CEE_POP:
            {
                if (impStackTop().seTypeInfo.GetSoaRefOperand() != nullptr)
                {
                    impPopStack(1);
                    break;
                }

                /* Pull the top value from the stack */
                op1 = impPopStack().val;

                /* Get hold of the type of the value being duplicated */

                lclTyp = genActualType(op1->gtType);

                /* Does the value have any side effects? */

                if ((op1->gtFlags & GTF_SIDE_EFFECT) || opts.compDbgCode)
                {
                    // Since we are throwing away the value, just normalize
                    // it to its address.  This is more efficient.

                    if (varTypeIsStruct(op1))
                    {
                        JITDUMP("\n ... CEE_POP struct ...\n");
                        DISPTREE(op1);
                        // If the value being produced comes from loading
                        // via an underlying address, just null check the address.
                        if (op1->OperIs(GT_IND, GT_BLK))
                        {
                            gtChangeOperToNullCheck(op1);
                        }
                        else
                        {
                            GenTreeFlags indirFlags;
                            op1 = impGetNodeAddr(op1, CHECK_SPILL_ALL, GTF_EMPTY, &indirFlags);
                        }

                        JITDUMP("\n ... optimized to ...\n");
                        DISPTREE(op1);
                    }

                    // If op1 is non-overflow cast, throw it away since it is useless.
                    // Another reason for throwing away the useless cast is in the context of
                    // implicit tail calls when the operand of pop is GT_CAST(GT_CALL(..)).
                    // The cast gets added as part of importing GT_CALL, which gets in the way
                    // of fgMorphCall() on the forms of tail call nodes that we assert.
                    if (op1->OperIs(GT_CAST) && !op1->gtOverflow())
                    {
                        op1 = op1->AsOp()->gtOp1;
                    }

                    if (!op1->OperIs(GT_CALL))
                    {
                        if ((op1->gtFlags & GTF_SIDE_EFFECT) != 0)
                        {
                            op1 = gtUnusedValNode(op1);
                        }
                        else
                        {
                            // Can't bash to NOP here because op1 can be referenced from `currentBlock->bbEntryState`,
                            // if we ever need to reimport we need a valid LCL_VAR on it.
                            op1 = gtNewNothingNode();
                        }
                    }

                    /* Append the value to the tree list */
                    goto SPILL_APPEND;
                }
                else
                {
                    if (op1->IsBoxedValue())
                    {
                        JITDUMP("\n CEE_POP box...\n");
                        gtTryRemoveBoxUpstreamEffects(op1);
                    }
                }

                /* No side effects - just throw the <BEEP> thing away */
            }
            break;

            case CEE_DUP:
            {
                StackEntry se   = impPopStack();
                if (se.seTypeInfo.GetSoaRefOperand() != nullptr)
                {
                    impPushOnStack(se.val, se.seTypeInfo);
                    impPushOnStack(gtNewMustThrowException(CORINFO_HELP_THROW_PLATFORM_NOT_SUPPORTED, TYP_BYREF, nullptr),
                                   se.seTypeInfo);
                    break;
                }

                GenTree*   tree = se.val;
                tiRetVal        = se.seTypeInfo;
                op1             = tree;

                // In unoptimized code we leave the decision of
                // cloning/creating temps up to impCloneExpr, while in
                // optimized code we prefer temps except for some cases we know
                // are profitable.

                if (opts.OptimizationEnabled())
                {
                    bool clone = false;
                    // Duplicate 0 and +0.0
                    if (op1->IsIntegralConst(0) || op1->IsFloatPositiveZero())
                    {
                        clone = true;
                    }
                    // Duplicate locals and addresses of them
                    else if (op1->IsLocal())
                    {
                        clone = true;
                    }
                    else if (op1->TypeIs(TYP_BYREF, TYP_I_IMPL) && impIsAddressInLocal(op1))
                    {
                        clone = true;
                    }

                    if (clone)
                    {
                        op2 = gtCloneExpr(op1);
                    }
                    else
                    {
                        const unsigned tmpNum = lvaGrabTemp(true DEBUGARG("dup spill"));
                        impStoreToTemp(tmpNum, op1, CHECK_SPILL_ALL);
                        var_types type = genActualType(lvaTable[tmpNum].TypeGet());

                        assert(lvaTable[tmpNum].lvSingleDef == 0);
                        lvaTable[tmpNum].lvSingleDef = 1;
                        JITDUMP("Marked V%02u as a single def local\n", tmpNum);
                        // Propagate type info to the temp from the stack and the original tree
                        if (type == TYP_REF)
                        {
                            lvaSetClass(tmpNum, tree, tiRetVal.GetClassHandleForObjRef());
                        }

                        op1 = gtNewLclvNode(tmpNum, type);
                        op2 = gtNewLclvNode(tmpNum, type);
                    }
                }
                else
                {
                    op1 = impCloneExpr(op1, &op2, CHECK_SPILL_ALL, nullptr DEBUGARG("DUP instruction"));
                }

                assert(!(op1->gtFlags & GTF_GLOB_EFFECT) && !(op2->gtFlags & GTF_GLOB_EFFECT));
                impPushOnStack(op1, tiRetVal);
                impPushOnStack(op2, tiRetVal);
            }
            break;

            case CEE_STIND_I1:
                lclTyp = TYP_BYTE;
                goto STIND;
            case CEE_STIND_I2:
                lclTyp = TYP_SHORT;
                goto STIND;
            case CEE_STIND_I4:
                lclTyp = TYP_INT;
                goto STIND;
            case CEE_STIND_I8:
                lclTyp = TYP_LONG;
                goto STIND;
            case CEE_STIND_I:
                lclTyp = TYP_I_IMPL;
                goto STIND;
            case CEE_STIND_REF:
                lclTyp = TYP_REF;
                goto STIND;
            case CEE_STIND_R4:
                lclTyp = TYP_FLOAT;
                goto STIND;
            case CEE_STIND_R8:
                lclTyp = TYP_DOUBLE;
                goto STIND;

            STIND:
                op2 = impPopStack().val; // value to store

            STIND_VALUE:
                op1 = impPopStack().val; // address to store to

                // you can indirect off of a TYP_I_IMPL (if we are in C) or a BYREF
                assertImp(genActualType(op1->gtType) == TYP_I_IMPL || op1->TypeIs(TYP_BYREF));

                impBashVarAddrsToI(op1, op2);

                // Allow a downcast of op2 from TYP_I_IMPL into a 32-bit Int for x86 JIT compatibility.
                // Allow an upcast of op2 from a 32-bit Int into TYP_I_IMPL for x86 JIT compatibility.
                op2 = impImplicitIorI4Cast(op2, lclTyp);
                op2 = impImplicitR4orR8Cast(op2, lclTyp);

                if (opcode == CEE_STIND_REF)
                {
                    // STIND_REF can be used to store TYP_INT, TYP_I_IMPL, TYP_REF, or TYP_BYREF
                    assertImp(varTypeIsIntOrI(op2->gtType) || varTypeIsGC(op2->gtType));
                    lclTyp = genActualType(op2->TypeGet());
                }

// Check target type.
#ifdef DEBUG
                if (op2->TypeIs(TYP_BYREF) || lclTyp == TYP_BYREF)
                {
                    if (op2->TypeIs(TYP_BYREF))
                    {
                        assertImp(lclTyp == TYP_BYREF || lclTyp == TYP_I_IMPL);
                    }
                    else if (lclTyp == TYP_BYREF)
                    {
                        assertImp(op2->TypeIs(TYP_BYREF) || varTypeIsIntOrI(op2->gtType));
                    }
                }
                else
                {
                    assertImp(genActualType(op2->gtType) == genActualType(lclTyp) ||
                              ((lclTyp == TYP_I_IMPL) && (genActualType(op2->gtType) == TYP_INT)) ||
                              (varTypeIsFloating(op2->gtType) && varTypeIsFloating(lclTyp)));
                }
#endif

                op1 = gtNewStoreIndNode(lclTyp, op1, op2, impPrefixFlagsToIndirFlags(prefixFlags));
                goto SPILL_APPEND;

            case CEE_LDIND_I1:
                lclTyp = TYP_BYTE;
                goto LDIND;
            case CEE_LDIND_I2:
                lclTyp = TYP_SHORT;
                goto LDIND;
            case CEE_LDIND_U4:
            case CEE_LDIND_I4:
                lclTyp = TYP_INT;
                goto LDIND;
            case CEE_LDIND_I8:
                lclTyp = TYP_LONG;
                goto LDIND;
            case CEE_LDIND_REF:
                lclTyp = TYP_REF;
                goto LDIND;
            case CEE_LDIND_I:
                lclTyp = TYP_I_IMPL;
                goto LDIND;
            case CEE_LDIND_R4:
                lclTyp = TYP_FLOAT;
                goto LDIND;
            case CEE_LDIND_R8:
                lclTyp = TYP_DOUBLE;
                goto LDIND;
            case CEE_LDIND_U1:
                lclTyp = TYP_UBYTE;
                goto LDIND;
            case CEE_LDIND_U2:
                lclTyp = TYP_USHORT;
                goto LDIND;
            LDIND:

                op1 = impPopStack().val; // address to load from
                impBashVarAddrsToI(op1);

#ifdef TARGET_64BIT
                // Allow an upcast of op1 from a 32-bit Int into TYP_I_IMPL for x86 JIT compatibility
                //
                if (genActualType(op1->gtType) == TYP_INT)
                {
                    op1 = gtNewCastNode(TYP_I_IMPL, op1, false, TYP_I_IMPL);
                }
#endif

                assertImp(genActualType(op1->gtType) == TYP_I_IMPL || op1->TypeIs(TYP_BYREF));

                op1 = gtNewIndir(lclTyp, op1, impPrefixFlagsToIndirFlags(prefixFlags));
                impPushOnStack(op1, tiRetVal);
                break;

            case CEE_UNALIGNED:

                assert(sz == 1);
                val = getU1LittleEndian(codeAddr);
                ++codeAddr;
                JITDUMP(" %u", val);
                if ((val != 1) && (val != 2) && (val != 4))
                {
                    BADCODE("Alignment unaligned. must be 1, 2, or 4");
                }

                prefixFlags |= PREFIX_UNALIGNED;

                impValidateMemoryAccessOpcode(codeAddr, codeEndp, false);

            PREFIX:
                opcode     = (OPCODE)getU1LittleEndian(codeAddr);
                opcodeOffs = (IL_OFFSET)(codeAddr - info.compCode);
                codeAddr += sizeof(int8_t);
                goto DECODE_OPCODE;

            case CEE_VOLATILE:

                prefixFlags |= PREFIX_VOLATILE;

                impValidateMemoryAccessOpcode(codeAddr, codeEndp, true);

                assert(sz == 0);
                goto PREFIX;

            case CEE_LDFTN:
            {
                // Need to do a lookup here so that we perform an access check
                // and do a NOWAY if protections are violated
                _impResolveToken(CORINFO_TOKENKIND_Method);

                JITDUMP(" %08X", resolvedToken.token);

                eeGetCallInfo(&resolvedToken, (prefixFlags & PREFIX_CONSTRAINED) ? &constrainedResolvedToken : nullptr,
                              CORINFO_CALLINFO_SECURITYCHECKS | CORINFO_CALLINFO_LDFTN, &callInfo);

                // This check really only applies to intrinsic Array.Address methods
                if (callInfo.sig.callConv & CORINFO_CALLCONV_PARAMTYPE)
                {
                    NO_WAY("Currently do not support LDFTN of Parameterized functions");
                }

                // Do this before DO_LDFTN since CEE_LDVIRTFN does it on its own.
                impHandleAccessAllowed(callInfo.accessAllowed, &callInfo.callsiteCalloutHelper);

            DO_LDFTN:
                op1 = impMethodPointer(&callInfo);

                if (compDonotInline())
                {
                    return;
                }

                // Call info may have more precise information about the function than
                // the resolved token.
                mdToken constrainedToken     = prefixFlags & PREFIX_CONSTRAINED ? constrainedResolvedToken.token : 0;
                methodPointerInfo* heapToken = impAllocateMethodPointerInfo(resolvedToken, constrainedToken);
                assert(callInfo.hMethod != nullptr);
                heapToken->m_token.hMethod = callInfo.hMethod;
                impPushOnStack(op1, typeInfo(heapToken));

                break;
            }

            case CEE_LDVIRTFTN:
            {
                /* Get the method token */

                _impResolveToken(CORINFO_TOKENKIND_Method);

                JITDUMP(" %08X", resolvedToken.token);

                eeGetCallInfo(&resolvedToken, nullptr /* constraint typeRef */,
                              CORINFO_CALLINFO_SECURITYCHECKS | CORINFO_CALLINFO_LDFTN | CORINFO_CALLINFO_CALLVIRT,
                              &callInfo);

                // This check really only applies to intrinsic Array.Address methods
                if (callInfo.sig.callConv & CORINFO_CALLCONV_PARAMTYPE)
                {
                    NO_WAY("Currently do not support LDFTN of Parameterized functions");
                }

                mflags = callInfo.methodFlags;

                impHandleAccessAllowed(callInfo.accessAllowed, &callInfo.callsiteCalloutHelper);

                if (compIsForInlining())
                {
                    if (mflags & (CORINFO_FLG_FINAL | CORINFO_FLG_STATIC) || !(mflags & CORINFO_FLG_VIRTUAL))
                    {
                        compInlineResult->NoteFatal(InlineObservation::CALLSITE_LDVIRTFN_ON_NON_VIRTUAL);
                        return;
                    }
                }

                CORINFO_SIG_INFO& ftnSig = callInfo.sig;

                /* Get the object-ref */
                op1 = impPopStack().val;
                assertImp(op1->TypeIs(TYP_REF));

                const bool useLdftn = IsAot() ? (callInfo.kind != CORINFO_VIRTUALCALL_LDVIRTFTN)
                                              : ((mflags & (CORINFO_FLG_FINAL | CORINFO_FLG_STATIC)) != 0 ||
                                                 (mflags & CORINFO_FLG_VIRTUAL) == 0);
                if (useLdftn)
                {
                    // A direct lookup discards the receiver. Preserve its evaluation and ldvirtftn's null check.
                    if (fgAddrCouldBeNull(op1))
                    {
                        impAppendTree(gtNewNullCheck(op1), CHECK_SPILL_ALL, impCurStmtDI);
                    }
                    else if ((op1->gtFlags & GTF_SIDE_EFFECT) != 0)
                    {
                        impAppendTree(gtUnusedValNode(op1), CHECK_SPILL_ALL, impCurStmtDI);
                    }
                    goto DO_LDFTN;
                }

                // NativeAOT can fold the virtual lookup into a delegate constructor helper that reads the vtable
                // outside managed code. Check in the caller and use the same receiver for the lookup.
                if (IsNativeAot() && fgAddrCouldBeNull(op1))
                {
                    GenTree* receiver;
                    op1 = impCloneExpr(op1, &receiver, CHECK_SPILL_ALL, nullptr DEBUGARG("ldvirtftn receiver"));
                    impAppendTree(gtNewNullCheck(receiver), CHECK_SPILL_ALL, impCurStmtDI);
                }

                GenTree* fptr = impImportLdvirtftn(op1, &resolvedToken, &callInfo);
                if (compDonotInline())
                {
                    return;
                }

                methodPointerInfo* heapToken = impAllocateMethodPointerInfo(resolvedToken, 0);

                assert(heapToken->m_token.tokenType == CORINFO_TOKENKIND_Method);
                assert(callInfo.hMethod != nullptr);

                heapToken->m_token.tokenType = CORINFO_TOKENKIND_Ldvirtftn;
                heapToken->m_token.hMethod   = callInfo.hMethod;
                impPushOnStack(fptr, typeInfo(heapToken));

                break;
            }

            case CEE_CONSTRAINED:

                assertImp(sz == sizeof(unsigned));
                impResolveToken(codeAddr, &constrainedResolvedToken, CORINFO_TOKENKIND_Constrained);
                codeAddr += sizeof(unsigned); // prefix instructions must increment codeAddr manually
                JITDUMP(" (%08X) ", constrainedResolvedToken.token);

                prefixFlags |= PREFIX_CONSTRAINED;

                {
                    OPCODE actualOpcode = impGetNonPrefixOpcode(codeAddr, codeEndp);
                    if (actualOpcode != CEE_CALLVIRT && actualOpcode != CEE_CALL && actualOpcode != CEE_LDFTN)
                    {
                        BADCODE("constrained. has to be followed by callvirt, call or ldftn");
                    }
                }

                goto PREFIX;

            case CEE_READONLY:
                JITDUMP(" readonly.");

                prefixFlags |= PREFIX_READONLY;

                {
                    OPCODE actualOpcode = impGetNonPrefixOpcode(codeAddr, codeEndp);
                    if (actualOpcode != CEE_LDELEMA && !impOpcodeIsCallOpcode(actualOpcode))
                    {
                        BADCODE("readonly. has to be followed by ldelema or call");
                    }
                }

                assert(sz == 0);
                goto PREFIX;

            case CEE_TAILCALL:
                JITDUMP(" tail.");

                prefixFlags |= PREFIX_TAILCALL_EXPLICIT;

                {
                    OPCODE actualOpcode = impGetNonPrefixOpcode(codeAddr, codeEndp);
                    if (!impOpcodeIsCallOpcode(actualOpcode))
                    {
                        BADCODE("tailcall. has to be followed by call, callvirt or calli");
                    }

                    if (compIsAsyncVersion())
                    {
                        // In async versions we just ignore tail.
                        prefixFlags &= ~PREFIX_TAILCALL_EXPLICIT;
                    }
                }
                assert(sz == 0);
                goto PREFIX;

            case CEE_NEWOBJ:

                /* Since we will implicitly insert newObjThisPtr at the start of the
                   argument list, spill any GTF_ORDER_SIDEEFF */
                impSpillSpecialSideEff();

                /* NEWOBJ does not respond to TAIL */
                prefixFlags &= ~PREFIX_TAILCALL_EXPLICIT;

                /* NEWOBJ does not respond to CONSTRAINED */
                prefixFlags &= ~PREFIX_CONSTRAINED;

                _impResolveToken(CORINFO_TOKENKIND_NewObj);

                eeGetCallInfo(&resolvedToken, nullptr /* constraint typeRef*/,
                              CORINFO_CALLINFO_SECURITYCHECKS | CORINFO_CALLINFO_ALLOWINSTPARAM, &callInfo);

                mflags = callInfo.methodFlags;

                if ((mflags & (CORINFO_FLG_STATIC | CORINFO_FLG_ABSTRACT)) != 0)
                {
                    BADCODE("newobj on static or abstract method");
                }

                // Insert the security callout before any actual code is generated
                impHandleAccessAllowed(callInfo.accessAllowed, &callInfo.callsiteCalloutHelper);

                if (impImportSoaSpan(resolvedToken.hClass, callInfo.sig))
                    break;

                // There are three different cases for new.
                // Object size is variable (depends on arguments).
                //      1) Object is an array (arrays treated specially by the EE)
                //      2) Object is some other variable sized object (e.g. String)
                //      3) Class Size can be determined beforehand (normal case)
                // In the first case, we need to call a NEWOBJ helper (multinewarray).
                // In the second case we call the constructor with a '0' this pointer.
                // In the third case we alloc the memory, then call the constructor.

                clsFlags = callInfo.classFlags;
                if (clsFlags & CORINFO_FLG_ARRAY)
                {
                    // Arrays need to call the NEWOBJ helper.
                    assertImp(clsFlags & CORINFO_FLG_VAROBJSIZE);

                    impImportNewObjArray(&resolvedToken, &callInfo);
                    if (compDonotInline())
                    {
                        return;
                    }

                    callTyp = TYP_REF;
                    break;
                }
                // At present this can only be String
                else if (clsFlags & CORINFO_FLG_VAROBJSIZE)
                {
                    // Skip this thisPtr argument
                    newObjThisPtr = nullptr;

                    /* Remember that this basic block contains 'new' of an object */
                    block->SetFlags(BBF_HAS_NEWOBJ);
                    optMethodFlags |= OMF_HAS_NEWOBJ;
                }
                else
                {
                    // This is the normal case where the size of the object is
                    // fixed.  Allocate the memory and call the constructor.

                    // Note: We cannot add a peep to avoid use of temp here
                    // because we don't have enough interference info to detect when
                    // sources and destination interfere, example: s = new S(ref);

                    // TODO: We find the correct place to introduce a general
                    // reverse copy prop for struct return values from newobj or
                    // any function returning structs.

                    /* get a temporary for the new object */
                    lclNum = lvaGrabTemp(true DEBUGARG("NewObj constructor temp"));
                    if (compDonotInline())
                    {
                        // Fail fast if lvaGrabTemp fails with CALLSITE_TOO_MANY_LOCALS.
                        assert(compInlineResult->GetObservation() == InlineObservation::CALLSITE_TOO_MANY_LOCALS);
                        return;
                    }

                    // In the value class case we only need clsHnd for size calcs.
                    //
                    // The lookup of the code pointer will be handled by CALL in this case
                    if (clsFlags & CORINFO_FLG_VALUECLASS)
                    {
                        if (compIsForInlining())
                        {
                            // If value class has GC fields, inform the inliner. It may choose to
                            // bail out on the inline.
                            DWORD typeFlags = info.compCompHnd->getClassAttribs(resolvedToken.hClass);
                            if ((typeFlags & CORINFO_FLG_CONTAINS_GC_PTR) != 0)
                            {
                                compInlineResult->Note(InlineObservation::CALLEE_HAS_GC_STRUCT);
                                if (compInlineResult->IsFailure())
                                {
                                    return;
                                }

                                // Do further notification in the case where the call site is rare;
                                // some policies do not track the relative hotness of call sites for
                                // "always" inline cases.
                                if (impInlineInfo->iciBlock->isRunRarely())
                                {
                                    compInlineResult->Note(InlineObservation::CALLSITE_RARE_GC_STRUCT);
                                    if (compInlineResult->IsFailure())
                                    {
                                        return;
                                    }
                                }
                            }
                        }

                        CorInfoType jitTyp = info.compCompHnd->asCorInfoType(resolvedToken.hClass);

                        if (impIsPrimitive(jitTyp))
                        {
                            lvaTable[lclNum].lvType = JITtype2varType(jitTyp);
                        }
                        else
                        {
                            // The local variable itself is the allocated space.
                            // Here we need unsafe value cls check, since the address of struct is taken for further use
                            // and potentially exploitable.
                            lvaSetStruct(lclNum, resolvedToken.hClass, true /* unsafe value cls check */);
                        }

                        bool bbInALoop  = impBlockIsInALoop(block);
                        bool bbIsReturn = block->KindIs(BBJ_RETURN) &&
                                          (!compIsForInlining() || (impInlineInfo->iciBlock->KindIs(BBJ_RETURN)));
                        LclVarDsc* const lclDsc = lvaGetDesc(lclNum);
                        if (fgVarNeedsExplicitZeroInit(lclNum, bbInALoop, bbIsReturn))
                        {
                            // Append a tree to zero-out the temp
                            GenTree* newObjInit =
                                gtNewZeroConNode(lclDsc->TypeIs(TYP_STRUCT) ? TYP_INT : lclDsc->TypeGet());

                            impStoreToTemp(lclNum, newObjInit, CHECK_SPILL_NONE);
                        }
                        else
                        {
                            JITDUMP("\nSuppressing zero-init for V%02u -- expect to zero in prolog\n", lclNum);
                            lclDsc->lvSuppressedZeroInit = 1;
                            compSuppressedZeroInit       = true;
                        }

                        // The constructor may store "this", with subsequent code mutating the underlying local
                        // through the captured reference. To correctly spill the node we'll push onto the stack
                        // in such a case, we must mark the temp as potentially aliased.
                        lclDsc->lvHasLdAddrOp = true;

                        // Obtain the address of the temp
                        newObjThisPtr = gtNewLclVarAddrNode(lclNum, TYP_BYREF);
                    }
                    else
                    {
                        // If we're newing up a finalizable object, spill anything that can cause exceptions.
                        //
                        bool            hasSideEffects = false;
                        CorInfoHelpFunc newHelper =
                            info.compCompHnd->getNewHelper(resolvedToken.hClass, &hasSideEffects);

                        if (hasSideEffects)
                        {
                            JITDUMP("\nSpilling stack for finalizable newobj\n");
                            impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("finalizable newobj spill"));
                        }

                        const bool useParent = true;
                        op1                  = gtNewAllocObjNode(&resolvedToken, info.compMethodHnd, useParent);
                        if (op1 == nullptr)
                        {
                            return;
                        }

                        // Flag if this allocation happens within a method that uses the static empty
                        // pattern (if we stack allocate this object, we can optimize the empty side away)
                        //
                        if (lookupNamedIntrinsic(info.compMethodHnd) == NI_System_SZArrayHelper_GetEnumerator)
                        {
                            JITDUMP("Allocation is part of empty static pattern\n");
                            op1->gtFlags |= GTF_ALLOCOBJ_EMPTY_STATIC;
                        }

                        // If the method being imported is an inlinee, and the original call was flagged
                        // for possible enumerator cloning, flag the allocation as well.
                        //
                        if (compIsForInlining() && hasImpEnumeratorGdvLocalMap())
                        {
                            NodeToUnsignedMap* const map           = getImpEnumeratorGdvLocalMap();
                            unsigned                 enumeratorLcl = BAD_VAR_NUM;
                            GenTreeCall* const       call          = impInlineInfo->iciCall;
                            if (map->Lookup(call, &enumeratorLcl))
                            {
                                JITDUMP("Flagging [%06u] for enumerator cloning via V%02u\n", dspTreeID(op1),
                                        enumeratorLcl);
                                map->Remove(call);
                                map->Set(op1, enumeratorLcl);
                            }
                        }

                        // Remember that this basic block contains 'new' of an object
                        block->SetFlags(BBF_HAS_NEWOBJ);
                        optMethodFlags |= OMF_HAS_NEWOBJ;

                        // Append the store to the temp/local. Dont need to spill at all as
                        // we are just calling an EE-Jit helper which can only cause
                        // an (async) OutOfMemoryException.

                        // We assign the newly allocated object (by a GT_ALLOCOBJ node)
                        // to a temp. Note that the pattern "temp = allocObj" is required
                        // by ObjectAllocator phase to be able to determine GT_ALLOCOBJ nodes
                        // without exhaustive walk over all expressions.

                        impStoreToTemp(lclNum, op1, CHECK_SPILL_NONE);

                        assert(lvaTable[lclNum].lvSingleDef == 0);
                        lvaTable[lclNum].lvSingleDef = 1;
                        JITDUMP("Marked V%02u as a single def local\n", lclNum);
                        lvaSetClass(lclNum, resolvedToken.hClass, true /* is Exact */);

                        newObjThisPtr = gtNewLclvNode(lclNum, TYP_REF);
                    }
                }
                goto CALL;

            case CEE_CALLI:

                /* CALLI does not respond to CONSTRAINED */
                prefixFlags &= ~PREFIX_CONSTRAINED;

                if (prefixFlags == 0 && impConsumeSoaCalli(getU4LittleEndian(codeAddr)))
                    break;

                FALLTHROUGH;

            case CEE_CALLVIRT:
            case CEE_CALL:
                if (opcode != CEE_CALLI && prefixFlags == 0 && impConsumeSoaRefCall(codeAddr - 1, codeEndp))
                    break;
                if (opcode == CEE_CALLVIRT && prefixFlags == PREFIX_CONSTRAINED &&
                    (info.compCompHnd->getClassAttribs(constrainedResolvedToken.hClass) & CORINFO_FLG_SOA_PROTOTYPE) != 0 &&
                    impConsumeSoaArgumentList(codeAddr - 1, codeEndp, false, &constrainedResolvedToken))
                    break;

                if (codeAddr == soaRefSetterToken)
                {
                    assert(opcode == CEE_CALL);
                    impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("SoA ref local setter"));
                    GenTree* value = impPopStack().val;
                    GenTree* address = impPopStack().val;
                    if (soaRefSetterType == TYP_UNDEF)
                    {
                        impSoaArrayAccess(soaRefStore->elementClass, soaRefStore->flags,
                                          gtNewLclvNode(soaRefStore->array, TYP_REF),
                                          gtNewLclvNode(soaRefStore->index, TYP_I_IMPL), value, soaRefStore->raw);
                    }
                    else
                    {
                        impAppendTree(gtNewStoreValueNode(soaRefSetterType, soaRefSetterLayout, address, value),
                                      CHECK_SPILL_ALL, impCurStmtDI);
                    }
                    soaRefSetterToken = nullptr;
                    break;
                }

                // We can't call getCallInfo on the token from a CALLI, but we need it in
                // many other places.  We unfortunately embed that knowledge here.
                if (opcode != CEE_CALLI)
                {
                    bool        isAwait            = false;
                    int         configVal          = -1; // -1 not configured, 0/1 configured to false/true
                    const BYTE* codeAddrAfterMatch = nullptr;
                    IL_OFFSET   awaitOffset        = BAD_IL_OFFSET;

                    if (compIsAsyncVersion())
                    {
                        int numBytesMatched;
                        if (((info.compFlags & CORINFO_FLG_SYNCH) == 0) &&
                            impMatchAsyncVersionTailCall(codeAddr + sz, codeEndp, &prefixFlags, &numBytesMatched))
                        {
                            JITDUMP("\nRecognized tail-call in async version\n");
                            isAwait     = true;
                            awaitOffset = (IL_OFFSET)(codeAddr - 1 - info.compCode);
                            prefixFlags |= PREFIX_IS_ASYNC_VERSION_TAIL_AWAIT;
                            // Consume number of bytes matched. Note `codeAddr` points at the unconsumed token;
                            // the main loop will still do `codeAddr += sz` (token size) after this case.
                            codeAddrAfterMatch = codeAddr + numBytesMatched;
                        }
                    }
                    else
                    {
#ifdef DEBUG
                        if (compIsAsync() && JitConfig.JitOptimizeAwait())
#else
                        if (compIsAsync())
#endif
                        {
                            codeAddrAfterMatch = impMatchTaskAwaitPattern(codeAddr, codeEndp, &configVal, &awaitOffset);
                            if (codeAddrAfterMatch != nullptr)
                            {
                                JITDUMP("\nRecognized await%s\n",
                                        configVal == 0 ? " (with ConfigureAwait(false))" : "");

                                isAwait = true;
                                prefixFlags |= PREFIX_IS_TASK_AWAIT;
                                if (configVal != 0)
                                {
                                    prefixFlags |= PREFIX_TASK_AWAIT_CONTINUE_ON_CAPTURED_CONTEXT;
                                }
                            }
                        }
                    }

                    if (isAwait)
                    {
                        _impResolveToken(CORINFO_TOKENKIND_Await);
                        if ((resolvedToken.hMethod == NO_METHOD_HANDLE) || !impCheckOptimizeAwait(awaitOffset))
                        {
                            // This can happen in cases when the Task-returning method is not a runtime Async
                            // function. For example "T M1<T>(T arg) => arg" when called with a Task argument.
                            // It can also happen generally if the VM does not think using the async entry point
                            // is worth it. Treat these as a regular call that is Awaited.
                            _impResolveToken(CORINFO_TOKENKIND_Method);
                            prefixFlags &= ~(PREFIX_IS_TASK_AWAIT | PREFIX_TASK_AWAIT_CONTINUE_ON_CAPTURED_CONTEXT |
                                             PREFIX_IS_ASYNC_VERSION_TAIL_AWAIT);
                            isAwait = false;

                            JITDUMP("\nNo async variant provided by VM, treating as regular call that is awaited\n");
                        }
                    }
                    else
                    {
                        _impResolveToken(CORINFO_TOKENKIND_Method);
                    }

                    CORINFO_CALLINFO_FLAGS flags = CORINFO_CALLINFO_ALLOWINSTPARAM | CORINFO_CALLINFO_SECURITYCHECKS;
                    if (opcode == CEE_CALLVIRT)
                    {
                        flags |= CORINFO_CALLINFO_CALLVIRT;
                    }

                    eeGetCallInfo(&resolvedToken,
                                  (prefixFlags & PREFIX_CONSTRAINED) ? &constrainedResolvedToken : nullptr, flags,
                                  &callInfo);
                    if ((prefixFlags == 0) && ((callInfo.methodFlags & CORINFO_FLG_INTRINSIC) != 0) &&
                        (callInfo.kind == CORINFO_CALL) && (callInfo.accessAllowed == CORINFO_ACCESS_ALLOWED))
                    {
                        const unsigned consumed = impTrySoaSpanFieldLoad(resolvedToken, callInfo.sig, codeAddr + sz, codeEndp);
                        if (consumed != 0)
                        {
                            sz += consumed;
                            break;
                        }
                    }
                    if ((opcode == CEE_CALL || opcode == CEE_CALLVIRT) && prefixFlags == 0 &&
                        callInfo.sig.retType == CORINFO_TYPE_BYREF &&
                        (callInfo.methodFlags & CORINFO_FLG_SOA_ROW_REF_ENTRY) != 0 &&
                        impConsumeSoaArgumentList(codeAddr - 1, codeEndp, true))
                        break;

                    if (isAwait)
                    {
                        // If the synchronous call is a thunk then it means the async variant is not a thunk and we
                        // prefer to directly call it. Skip the await pattern to the last token.
                        codeAddr   = codeAddrAfterMatch;
                        opcodeOffs = awaitOffset;
                    }
                }
                else
                {
                    // Suppress uninitialized use warning.
                    memset(&resolvedToken, 0, sizeof(resolvedToken));
                    memset(&callInfo, 0, sizeof(callInfo));

                    resolvedToken.token        = getU4LittleEndian(codeAddr);
                    resolvedToken.tokenContext = impTokenLookupContextHandle;
                    resolvedToken.tokenScope   = info.compScopeHnd;
                }

            CALL: // memberRef should be set.
                // newObjThisPtr should be set for CEE_NEWOBJ

                // The recognized specialized consumer already handled this call.
                // Remaining calls receive the rejection tree for a logical argument
                // while logical references lower on the stack stay pending.
                unsigned ordinaryArgCount;
                if (opcode == CEE_CALLI)
                {
                    ordinaryArgCount = impStackHeight();
                }
                else
                {
                    ordinaryArgCount = callInfo.sig.totalILArgs();
                    if (opcode == CEE_NEWOBJ && callInfo.sig.hasImplicitThis())
                        ordinaryArgCount--;
                    ordinaryArgCount = min(ordinaryArgCount, impStackHeight());
                }
                for (unsigned arg = 0; arg < ordinaryArgCount; arg++)
                {
                    typeInfo& type = impStackTop(arg).seTypeInfo;
                    if (type.GetSoaRefOperand() != nullptr)
                        type = typeInfo(TYP_BYREF);
                }

                JITDUMP(" %08X", resolvedToken.token);
                constraintCall = (prefixFlags & PREFIX_CONSTRAINED) != 0;

                bool newBBcreatedForTailcallStress;
                bool passedStressModeValidation;

                newBBcreatedForTailcallStress = false;
                passedStressModeValidation    = true;

                if (compIsForInlining())
                {
                    if (compDonotInline())
                    {
                        return;
                    }
                    // We rule out inlinees with explicit tail calls in fgMakeBasicBlocks.
                    assert((prefixFlags & PREFIX_TAILCALL_EXPLICIT) == 0);
                }
#ifdef DEBUG
                else if (compTailCallStress())
                {
                    // Have we created a new BB after the "call" instruction in fgMakeBasicBlocks()?
                    // Tail call stress only recognizes call+ret patterns and forces them to be
                    // explicit tail prefixed calls.  Also fgMakeBasicBlocks() under tail call stress
                    // doesn't import 'ret' opcode following the call into the basic block containing
                    // the call instead imports it to a new basic block.  Note that fgMakeBasicBlocks()
                    // is already checking that there is an opcode following call and hence it is
                    // safe here to read next opcode without bounds check.
                    newBBcreatedForTailcallStress =
                        impOpcodeIsCallOpcode(opcode) && // Current opcode is a CALL, (not a CEE_NEWOBJ). So, don't
                                                         // make it jump to RET.
                        (OPCODE)getU1LittleEndian(codeAddr + sz) == CEE_RET; // Next opcode is a CEE_RET

                    bool hasTailPrefix = (prefixFlags & PREFIX_TAILCALL_EXPLICIT);
                    if (newBBcreatedForTailcallStress && !hasTailPrefix)
                    {
                        // Don't stress-tailcall named intrinsics: many of them are imported as
                        // non-CALL IR nodes (e.g. GC.KeepAlive -> GT_KEEPALIVE), which would
                        // leave a BBJ_RETURN block that doesn't end in a CALL/RETURN and
                        // confuse later phases (see
                        // https://github.com/dotnet/runtime/issues/122479). Suppress both the
                        // explicit and the implicit tailcall promotion in that case.
                        if ((callInfo.methodFlags & CORINFO_FLG_INTRINSIC) != 0)
                        {
                            JITDUMP(" (Tailcall stress: skipping intrinsic)");
                            passedStressModeValidation = false;
                        }
                        else
                        {
                            // Do a more detailed evaluation of legality
                            const bool passedConstraintCheck =
                                checkTailCallConstraint(opcode, &resolvedToken,
                                                        constraintCall ? &constrainedResolvedToken : nullptr);

                            // Avoid setting compHasBackwardsJump = true via tail call stress if the method cannot have
                            // patchpoints.
                            //
                            const bool mayHavePatchpoints = opts.jitFlags->IsSet(JitFlags::JIT_FLAG_TIER0) &&
                                                            (JitConfig.TC_OnStackReplacement() > 0) &&
                                                            compCanHavePatchpoints();
                            if (passedConstraintCheck && (mayHavePatchpoints || compHasBackwardJump))
                            {
                                // Now check with the runtime
                                CORINFO_METHOD_HANDLE declaredCalleeHnd = callInfo.hMethod;
                                bool                  isVirtual         = (callInfo.kind == CORINFO_VIRTUALCALL_STUB) ||
                                                 (callInfo.kind == CORINFO_VIRTUALCALL_VTABLE);
                                CORINFO_METHOD_HANDLE exactCalleeHnd = isVirtual ? nullptr : declaredCalleeHnd;
                                if (info.compCompHnd->canTailCall(info.compMethodHnd, declaredCalleeHnd, exactCalleeHnd,
                                                                  hasTailPrefix)) // Is it legal to do tailcall?
                                {
                                    // Stress the tailcall.
                                    JITDUMP(" (Tailcall stress: prefixFlags |= PREFIX_TAILCALL_EXPLICIT)");
                                    prefixFlags |= PREFIX_TAILCALL_EXPLICIT | PREFIX_TAILCALL_STRESS;
                                }
                                else
                                {
                                    // Runtime disallows this tail call
                                    JITDUMP(" (Tailcall stress: runtime preventing tailcall)");
                                    passedStressModeValidation = false;
                                }
                            }
                            else
                            {
                                // Constraints disallow this tail call
                                JITDUMP(" (Tailcall stress: constraint check failed)");
                                passedStressModeValidation = false;
                            }
                        }
                    }
                }
#endif

                // This is split up to avoid goto flow warnings.
                bool isRecursive;
                isRecursive = !compIsForInlining() && (callInfo.hMethod == info.compMethodHnd);

                // If we've already disqualified this call as a tail call under tail call stress,
                // don't consider it for implicit tail calling either.
                //
                // When not running under tail call stress, we may mark this call as an implicit
                // tail call candidate. We'll do an "equivalent" validation during impImportCall.
                //
                // Note that when running under tail call stress, a call marked as explicit
                // tail prefixed will not be considered for implicit tail calling.
                if (passedStressModeValidation &&
                    impIsImplicitTailCallCandidate(opcode, codeAddr + sz, codeEndp, prefixFlags, isRecursive))
                {
                    if (compIsForInlining())
                    {
#if FEATURE_TAILCALL_OPT_SHARED_RETURN
                        // Are we inlining at an implicit tail call site? If so the we can flag
                        // implicit tail call sites in the inline body. These call sites
                        // often end up in non BBJ_RETURN blocks, so only flag them when
                        // we're able to handle shared returns.
                        if (impInlineInfo->iciCall->IsImplicitTailCall())
                        {
                            JITDUMP("\n (Inline Implicit Tail call: prefixFlags |= PREFIX_TAILCALL_IMPLICIT)");
                            prefixFlags |= PREFIX_TAILCALL_IMPLICIT;
                        }
#endif // FEATURE_TAILCALL_OPT_SHARED_RETURN
                    }
                    else
                    {
                        JITDUMP("\n (Implicit Tail call: prefixFlags |= PREFIX_TAILCALL_IMPLICIT)");
                        prefixFlags |= PREFIX_TAILCALL_IMPLICIT;
                    }
                }

                // Treat this call as tail call for verification only if "tail" prefixed (i.e. explicit tail call).
                explicitTailCall = (prefixFlags & PREFIX_TAILCALL_EXPLICIT) != 0;
                readonlyCall     = (prefixFlags & PREFIX_READONLY) != 0;

                if (opcode != CEE_CALLI && opcode != CEE_NEWOBJ)
                {
                    // All calls and delegates need a security callout.
                    // For delegates, this is the call to the delegate constructor, not the access check on the
                    // LD(virt)FTN.
                    impHandleAccessAllowed(callInfo.accessAllowed, &callInfo.callsiteCalloutHelper);
                }

                callTyp = impImportCall(opcode, &resolvedToken, constraintCall ? &constrainedResolvedToken : nullptr,
                                        newObjThisPtr, prefixFlags, &callInfo, opcodeOffs);
                if (compDonotInline())
                {
                    // We do not check fails after lvaGrabTemp. It is covered with CoreCLR_13272 issue.
                    assert((callTyp == TYP_UNDEF) ||
                           (compInlineResult->GetObservation() == InlineObservation::CALLSITE_TOO_MANY_LOCALS));
                    return;
                }

                if (((prefixFlags & PREFIX_IS_TASK_AWAIT) != 0) &&
                    impIsCovariantAwait(callInfo.sig.retType, opcodeOffs))
                {
                    JITDUMP("\nDiscarding unused result after folded task await\n");
                    impDiscardTopOfStack();
                }

                // For tail awaits we also import the ret right after.
                // Also, we may have covariant cases like Task<int> return from a Task method,
                // and in those cases we end up with an extra IL stack entry here.
                if ((prefixFlags & PREFIX_IS_ASYNC_VERSION_TAIL_AWAIT) != 0)
                {
                    if ((info.compRetType == TYP_VOID) && (stackState.esStackDepth > 0))
                    {
                        JITDUMP("\nHave extra IL stack entry after tail await\n");
                        impDiscardTopOfStack();
                    }

                    prefixFlags &= ~PREFIX_TAILCALL;
                    goto RET;
                }

                // For explicit tailcalls import the ret as part of it.
                // If newBBcreatedForTailcallStress is true we have created a
                // new BB after the "call" instruction in fgMakeBasicBlocks().
                // So we need to jump to RET regardless.
                if (explicitTailCall || newBBcreatedForTailcallStress)
                {
                    assert(!compIsForInlining());
                    goto RET;
                }

                break;

            case CEE_LDFLD:
            case CEE_LDSFLD:
            case CEE_LDFLDA:
            case CEE_LDSFLDA:
            {
                bool isLoadAddress = (opcode == CEE_LDFLDA || opcode == CEE_LDSFLDA);
                bool isLoadStatic  = (opcode == CEE_LDSFLD || opcode == CEE_LDSFLDA);

                /* Get the CP_Fieldref index */
                assertImp(sz == sizeof(unsigned));

                _impResolveToken(CORINFO_TOKENKIND_Field);

                JITDUMP(" %08X", resolvedToken.token);

                GenTreeFlags indirFlags = impPrefixFlagsToIndirFlags(prefixFlags);
                int          aflags     = isLoadAddress ? CORINFO_ACCESS_ADDRESS : CORINFO_ACCESS_GET;
                GenTree*     obj        = nullptr;
                const SoaRefOperand* row = nullptr;

                if ((opcode == CEE_LDFLD) || (opcode == CEE_LDFLDA))
                {
                    StackEntry instance = impPopStack();
                    obj = instance.val;
                    row = instance.seTypeInfo.GetSoaRefOperand();

                    if (impIsThis(obj))
                    {
                        aflags |= CORINFO_ACCESS_THIS;
                    }
                }

                eeGetFieldInfo(&resolvedToken, (CORINFO_ACCESS_FLAGS)aflags, &fieldInfo);
                if ((fieldInfo.fieldFlags & CORINFO_FLG_FIELD_SOA_REF) != 0)
                {
                    if (compIsForInlining())
                    {
                        compInlineResult->NoteFatal(InlineObservation::CALLEE_LDFLD_NEEDS_HELPER);
                        return;
                    }
                    if (isLoadAddress || isLoadStatic || row != nullptr || prefixFlags != 0)
                        BADCODE("Unsupported SoA ref field load");
                    impAccessSoaRefField(fieldInfo, obj, nullptr);
                    break;
                }
                if ((row != nullptr) && ((prefixFlags & ~(PREFIX_VOLATILE | PREFIX_UNALIGNED)) == 0) &&
                    (fieldInfo.fieldAccessor == CORINFO_FIELD_INSTANCE) &&
                    (fieldInfo.accessAllowed == CORINFO_ACCESS_ALLOWED) &&
                    ((fieldInfo.fieldFlags & CORINFO_FLG_FIELD_INITCLASS) == 0) &&
                    (info.compCompHnd->getFieldClass(resolvedToken.hField) == row->elementClass))
                {
                    ClassLayout* layout;
                    const var_types type = TypeHandleToVarType(fieldInfo.fieldType, fieldInfo.structType, &layout);
                    const unsigned size = layout == nullptr ? genTypeSize(type) : layout->GetSize();
                    GenTree* address = impSoaFieldAddress(
                        info.compCompHnd->getClassAttribs(row->elementClass), fieldInfo.offset, size,
                        gtNewLclvNode(row->array, TYP_REF), gtNewLclvNode(row->index, TYP_I_IMPL), row->raw);
                    if (isLoadAddress)
                        impPushOnStack(address, typeInfo(TYP_BYREF));
                    else
                        impPushOnStack(gtNewLoadValueNode(type, layout, address, indirFlags | GTF_IND_NONFAULTING),
                                       makeTypeInfo(fieldInfo.fieldType, fieldInfo.structType));
                    break;
                }

                // Note we avoid resolving the normalized (struct) type just yet; we may not need it (for ld[s]flda).
                lclTyp = JITtype2varType(fieldInfo.fieldType);
                clsHnd = fieldInfo.structType;

                if (compIsForInlining())
                {
                    switch (fieldInfo.fieldAccessor)
                    {
                        case CORINFO_FIELD_INSTANCE_HELPER:
                        case CORINFO_FIELD_INSTANCE_ADDR_HELPER:
                        case CORINFO_FIELD_STATIC_ADDR_HELPER:
                        case CORINFO_FIELD_STATIC_TLS:
                            compInlineResult->NoteFatal(InlineObservation::CALLEE_LDFLD_NEEDS_HELPER);
                            return;

                        case CORINFO_FIELD_STATIC_READYTORUN_HELPER:
                            compInlineResult->NoteFatal(InlineObservation::CALLSITE_LDFLD_NEEDS_HELPER);
                            return;

                        default:
                            break;
                    }

                    if (!isLoadAddress && (fieldInfo.fieldFlags & CORINFO_FLG_FIELD_STATIC) && (lclTyp == TYP_STRUCT))
                    {
                        if ((info.compCompHnd->getTypeForPrimitiveValueClass(clsHnd) == CORINFO_TYPE_UNDEF) &&
                            !(info.compFlags & CORINFO_FLG_FORCEINLINE))
                        {
                            // Loading a static valuetype field usually will cause a JitHelper to be called
                            // for the static base. This will bloat the code.

                            // Make an exception - small getters (6 bytes of IL) returning initialized fields, e.g.:
                            //
                            //  static DateTime Foo { get; } = DateTime.Now;
                            //
                            bool isInitedFld = (opcode == CEE_LDSFLD) && (info.compILCodeSize <= 6) &&
                                               (fieldInfo.fieldFlags & CORINFO_FLG_FIELD_FINAL);
                            if (!isInitedFld)
                            {
                                compInlineResult->Note(InlineObservation::CALLEE_LDFLD_STATIC_VALUECLASS);
                                if (compInlineResult->IsFailure())
                                {
                                    return;
                                }
                            }
                        }
                    }
                }

                if (isLoadAddress)
                {
                    tiRetVal = typeInfo(TYP_BYREF);
                }
                else
                {
                    tiRetVal = makeTypeInfo(fieldInfo.fieldType, clsHnd);
                }

                impHandleAccessAllowed(fieldInfo.accessAllowed, &fieldInfo.accessCalloutHelper);

                // Raise InvalidProgramException if static load accesses non-static field
                if (isLoadStatic && ((fieldInfo.fieldFlags & CORINFO_FLG_FIELD_STATIC) == 0))
                {
                    BADCODE("static access on an instance field");
                }

                // We are using ldfld/a on a static field. We allow it, but need to get side-effect from obj.
                if ((fieldInfo.fieldFlags & CORINFO_FLG_FIELD_STATIC) && obj != nullptr)
                {
                    if (obj->gtFlags & GTF_SIDE_EFFECT)
                    {
                        obj = gtUnusedValNode(obj);
                        impAppendTree(obj, CHECK_SPILL_ALL, impCurStmtDI);
                    }
                    obj = nullptr;
                }

                bool usesHelper = false;

                switch (fieldInfo.fieldAccessor)
                {
                    case CORINFO_FIELD_INSTANCE:
#ifdef FEATURE_READYTORUN
                    case CORINFO_FIELD_INSTANCE_WITH_BASE:
#endif
                    {
                        // If the object is a struct, what we really want is
                        // for the field to operate on the address of the struct.
                        if (varTypeIsStruct(obj))
                        {
                            if (opcode != CEE_LDFLD)
                            {
                                BADCODE3("Unexpected opcode (has to be LDFLD)", ": %02X", (int)opcode);
                            }

                            // Get the address and any flags from the original access (volatile, unaligned, etc.)
                            GenTreeFlags objAddrFlags = GTF_EMPTY;
                            obj = impGetNodeAddr(obj, CHECK_SPILL_ALL, GTF_IND_MUST_PRESERVE_FLAGS, &objAddrFlags);

                            // Combine the flags from the object address with any prefix flags
                            indirFlags |= objAddrFlags;
                        }

                        op1 = gtNewFieldAddrNode(resolvedToken.hField, obj, fieldInfo.offset);

#ifdef FEATURE_READYTORUN
                        if (fieldInfo.fieldAccessor == CORINFO_FIELD_INSTANCE_WITH_BASE)
                        {
                            op1->AsFieldAddr()->gtFieldLookup = fieldInfo.fieldLookup;
                        }
#endif
                        if (StructHasOverlappingFields(info.compCompHnd->getClassAttribs(resolvedToken.hClass)))
                        {
                            op1->AsFieldAddr()->gtFldMayOverlap = true;
                        }

                        if (!isLoadAddress && compIsForInlining() &&
                            impInlineIsGuaranteedThisDerefBeforeAnySideEffects(nullptr, nullptr, obj,
                                                                               impInlineInfo->inlArgInfo))
                        {
                            impInlineInfo->thisDereferencedFirst = true;
                        }
                    }
                    break;

                    case CORINFO_FIELD_STATIC_TLS:
#ifdef TARGET_X86
                        // Legacy TLS access is implemented as intrinsic on x86 only
                        op1 = gtNewFieldAddrNode(TYP_I_IMPL, resolvedToken.hField, nullptr, fieldInfo.offset);
                        op1->gtFlags |= GTF_FLD_TLS; // fgMorphExpandTlsField will handle the transformation.
                        break;
#else
                        fieldInfo.fieldAccessor = CORINFO_FIELD_STATIC_ADDR_HELPER;
                        FALLTHROUGH;
#endif
                    case CORINFO_FIELD_STATIC_ADDR_HELPER:
                    case CORINFO_FIELD_INSTANCE_HELPER:
                    case CORINFO_FIELD_INSTANCE_ADDR_HELPER:
                        op1 = gtNewRefCOMfield(obj, &resolvedToken, (CORINFO_ACCESS_FLAGS)aflags, &fieldInfo, lclTyp,
                                               nullptr);
                        usesHelper = true;
                        break;

                    case CORINFO_FIELD_STATIC_TLS_MANAGED:
                        setMethodHasTlsFieldAccess();
                        FALLTHROUGH;
                    case CORINFO_FIELD_STATIC_SHARED_STATIC_HELPER:
                    case CORINFO_FIELD_STATIC_ADDRESS:
                    case CORINFO_FIELD_STATIC_RELOCATABLE:
                        // Volatile reads must retain their acquire semantics even when the value is constant.
                        if ((aflags & CORINFO_ACCESS_GET) && (fieldInfo.fieldFlags & CORINFO_FLG_FIELD_FINAL) &&
                            ((indirFlags & GTF_IND_VOLATILE) == 0))
                        {
                            GenTree* newTree = impImportStaticReadOnlyField(resolvedToken.hField, resolvedToken.hClass);

                            if (newTree != nullptr)
                            {
                                op1 = newTree;
                                goto FIELD_DONE;
                            }
                        }
                        FALLTHROUGH;

                    case CORINFO_FIELD_STATIC_RVA_ADDRESS:
                    case CORINFO_FIELD_STATIC_GENERICS_STATIC_HELPER:
                    case CORINFO_FIELD_STATIC_READYTORUN_HELPER:
                        op1 = impImportStaticFieldAddress(&resolvedToken, (CORINFO_ACCESS_FLAGS)aflags, &fieldInfo,
                                                          lclTyp, &indirFlags);
                        break;

                    case CORINFO_FIELD_INTRINSIC_ZERO:
                    {
                        assert(aflags & CORINFO_ACCESS_GET);
                        // Widen to stack type
                        lclTyp = genActualType(lclTyp);
                        op1    = gtNewIconNode(0, lclTyp);
                        goto FIELD_DONE;
                    }
                    break;

                    case CORINFO_FIELD_INTRINSIC_EMPTY_STRING:
                    {
                        assert(aflags & CORINFO_ACCESS_GET);

                        // Import String.Empty as "" (GT_CNS_STR with a fake SconCPX = 0)
                        op1 = gtNewSconNode(EMPTY_STRING_SCON, nullptr);
                        goto FIELD_DONE;
                    }
                    break;

                    case CORINFO_FIELD_INTRINSIC_ISLITTLEENDIAN:
                    {
                        assert(aflags & CORINFO_ACCESS_GET);
                        // Widen to stack type
                        lclTyp = genActualType(lclTyp);
#if BIGENDIAN
                        op1 = gtNewIconNode(0, lclTyp);
#else
                        op1 = gtNewIconNode(1, lclTyp);
#endif
                        goto FIELD_DONE;
                    }
                    break;

                    default:
                        assert(!"Unexpected fieldAccessor");
                }

                if (!isLoadAddress && !usesHelper)
                {
                    ClassLayout* layout;
                    lclTyp = TypeHandleToVarType(fieldInfo.fieldType, clsHnd, &layout);
                    op1    = (lclTyp == TYP_STRUCT) ? gtNewBlkIndir(layout, op1, indirFlags)
                                                    : gtNewIndir(lclTyp, op1, indirFlags);

                    impAnnotateFieldIndir(op1->AsIndir());
                }

                // Check if the class needs explicit initialization.
                if (fieldInfo.fieldFlags & CORINFO_FLG_FIELD_INITCLASS)
                {
                    GenTree* helperNode = impInitClass(&resolvedToken);
                    if (compDonotInline())
                    {
                        return;
                    }
                    if (helperNode != nullptr)
                    {
                        op1 = gtNewOperNode(GT_COMMA, op1->TypeGet(), helperNode, op1);
                    }
                }

            FIELD_DONE:
                impPushOnStack(op1, tiRetVal);
            }
            break;

            case CEE_STFLD:
            case CEE_STSFLD:
            {
                bool isStoreStatic = (opcode == CEE_STSFLD);

                /* Get the CP_Fieldref index */

                assertImp(sz == sizeof(unsigned));

                _impResolveToken(CORINFO_TOKENKIND_Field);

                JITDUMP(" %08X", resolvedToken.token);

                GenTreeFlags indirFlags = impPrefixFlagsToIndirFlags(prefixFlags);
                int          aflags     = CORINFO_ACCESS_SET;
                GenTree*     obj        = nullptr;

                eeGetFieldInfo(&resolvedToken, (CORINFO_ACCESS_FLAGS)aflags, &fieldInfo);

                if ((fieldInfo.fieldFlags & CORINFO_FLG_FIELD_SOA_REF) != 0)
                {
                    if (compIsForInlining())
                    {
                        compInlineResult->NoteFatal(InlineObservation::CALLEE_STFLD_NEEDS_HELPER);
                        return;
                    }
                    if (isStoreStatic || prefixFlags != 0)
                        BADCODE("Unsupported SoA ref field store");
                    impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("SoA ref field store operands"));
                    StackEntry value = impPopStack();
                    impAccessSoaRefField(fieldInfo, impPopStack().val, &value);
                    break;
                }

                ClassLayout* layout;
                lclTyp = TypeHandleToVarType(fieldInfo.fieldType, fieldInfo.structType, &layout);

                if (compIsForInlining())
                {
                    /* Is this a 'special' (COM) field? or a TLS ref static field?, field stored int GC heap? or
                     * per-inst static? */

                    switch (fieldInfo.fieldAccessor)
                    {
                        case CORINFO_FIELD_INSTANCE_HELPER:
                        case CORINFO_FIELD_INSTANCE_ADDR_HELPER:
                        case CORINFO_FIELD_STATIC_ADDR_HELPER:
                        case CORINFO_FIELD_STATIC_TLS:
                            compInlineResult->NoteFatal(InlineObservation::CALLEE_STFLD_NEEDS_HELPER);
                            return;

                        case CORINFO_FIELD_STATIC_GENERICS_STATIC_HELPER:
                        case CORINFO_FIELD_STATIC_READYTORUN_HELPER:
                            /* We may be able to inline the field accessors in specific instantiations of generic
                             * methods */
                            compInlineResult->NoteFatal(InlineObservation::CALLSITE_STFLD_NEEDS_HELPER);
                            return;

                        default:
                            break;
                    }
                }

                impHandleAccessAllowed(fieldInfo.accessAllowed, &fieldInfo.accessCalloutHelper);

                // Check if the class needs explicit initialization.
                if (fieldInfo.fieldFlags & CORINFO_FLG_FIELD_INITCLASS)
                {
                    GenTree* helperNode = impInitClass(&resolvedToken);
                    if (compDonotInline())
                    {
                        return;
                    }
                    if (helperNode != nullptr)
                    {
                        bool isHoistable =
                            info.compCompHnd->getClassAttribs(resolvedToken.hClass) & CORINFO_FLG_BEFOREFIELDINIT;
                        unsigned checkSpill = isHoistable ? CHECK_SPILL_NONE : CHECK_SPILL_ALL;
                        impAppendTree(helperNode, checkSpill, impCurStmtDI);
                    }
                }

                // Handle the cases that might trigger type initialization
                // (and possibly need to spill the tree for the stored value)
                bool expandAddrInline =
                    (fieldInfo.fieldAccessor == CORINFO_FIELD_INSTANCE) && !fgIsBigOffset(fieldInfo.offset);
                if ((opcode == CEE_STFLD) && (impStackHeight() >= 2))
                {
                    const SoaRefOperand* row = impStackTop(1).seTypeInfo.GetSoaRefOperand();
                    if (row != nullptr)
                    {
                        if (!expandAddrInline || ((prefixFlags & ~(PREFIX_VOLATILE | PREFIX_UNALIGNED)) != 0) ||
                            (fieldInfo.accessAllowed != CORINFO_ACCESS_ALLOWED) ||
                            ((fieldInfo.fieldFlags & CORINFO_FLG_FIELD_INITCLASS) != 0) ||
                            (info.compCompHnd->getFieldClass(resolvedToken.hField) != row->elementClass))
                        {
                            impStackTop(1).seTypeInfo = typeInfo(TYP_BYREF);
                        }
                        else
                        {
                            impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("SoA ref field store value"));
                            const unsigned size = (layout == nullptr) ? genTypeSize(lclTyp) : layout->GetSize();
                            GenTree* address = impSoaFieldAddress(
                                info.compCompHnd->getClassAttribs(row->elementClass), fieldInfo.offset, size,
                                gtNewLclvNode(row->array, TYP_REF), gtNewLclvNode(row->index, TYP_I_IMPL), row->raw);
                            impStackTop(1).val = address;
                            impStackTop(1).seTypeInfo = typeInfo(TYP_BYREF);
                            soaStoreToken = codeAddr;
                        }
                    }
                }
                switch (fieldInfo.fieldAccessor)
                {
                    case CORINFO_FIELD_INSTANCE:
#ifdef FEATURE_READYTORUN
                    case CORINFO_FIELD_INSTANCE_WITH_BASE:
#endif
                        // We will create STOREIND/STOREBLK(FIELD_ADDR(obj, fld), data).
                        // The required IL evaluation order is obj -> data -> nullcheck(obj) -> store.
                        // Take care not to reorder the data with the null check.
                        //
                        // When the field offset is small enough, we can expand the address
                        // inline and rely on the store itself to perform the null check,
                        // so no spill is needed.
                        if (!expandAddrInline && !impCanReorderWithNullCheck(impStackTop().val) &&
                            fgAddrCouldBeNull(impStackTop(1).val))
                        {
                            impSpillStackEntry(stackState.esStackDepth - 1,
                                               BAD_VAR_NUM DEBUGARG(false) DEBUGARG("non-reorderable data to stfld"));
                        }
                        break;
                    case CORINFO_FIELD_STATIC_TLS:
                    case CORINFO_FIELD_STATIC_ADDR_HELPER:
                    case CORINFO_FIELD_INSTANCE_HELPER:
                    case CORINFO_FIELD_INSTANCE_ADDR_HELPER:
                        // Nothing now - handled later
                        break;

                    case CORINFO_FIELD_STATIC_TLS_MANAGED:
                    case CORINFO_FIELD_STATIC_ADDRESS:
                    case CORINFO_FIELD_STATIC_RVA_ADDRESS:
                    case CORINFO_FIELD_STATIC_SHARED_STATIC_HELPER:
                    case CORINFO_FIELD_STATIC_GENERICS_STATIC_HELPER:
                    case CORINFO_FIELD_STATIC_READYTORUN_HELPER:
                    case CORINFO_FIELD_STATIC_RELOCATABLE:
                        bool isHoistable;
                        op1 = impImportStaticFieldAddress(&resolvedToken, (CORINFO_ACCESS_FLAGS)aflags, &fieldInfo,
                                                          lclTyp, &indirFlags, &isHoistable);

                        if (!isHoistable)
                        {
                            impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("value for stsfld with typeinit"));
                        }
                        else if (op1->TypeIs(TYP_BYREF) && gtTreeContainsAsyncCall(impStackTop().val))
                        {
                            // Spill if we have a byref address and the value to store contains
                            // an async call. This avoids keeping the byref live across an await.
                            impSpillSideEffects(true,
                                                CHECK_SPILL_ALL DEBUGARG("byref address with async call in value"));
                        }
                        break;

                    default:
                        assert(!"Unexpected fieldAccessor");
                }

                // Pull the value from the stack.
                op2 = impPopStack().val;

                if (opcode == CEE_STFLD)
                {
                    obj = impPopStack().val;

                    if (impIsThis(obj))
                    {
                        aflags |= CORINFO_ACCESS_THIS;
                    }
                }

                // Raise InvalidProgramException if static store accesses non-static field
                if (isStoreStatic && ((fieldInfo.fieldFlags & CORINFO_FLG_FIELD_STATIC) == 0))
                {
                    BADCODE("static access on an instance field");
                }

                // We are using stfld on a static field.
                // We allow it, but need to eval any side-effects for obj
                if ((fieldInfo.fieldFlags & CORINFO_FLG_FIELD_STATIC) && obj != nullptr)
                {
                    if (obj->gtFlags & GTF_SIDE_EFFECT)
                    {
                        obj = gtUnusedValNode(obj);
                        impAppendTree(obj, CHECK_SPILL_ALL, impCurStmtDI);
                    }
                    obj = nullptr;
                }

                // Handle the cases that use the stored value (obj).
                // Conveniently these don't trigger type initialization, so there aren't
                // any ordering issues between it and the tree for the stored value.
                switch (fieldInfo.fieldAccessor)
                {
                    case CORINFO_FIELD_INSTANCE:
#ifdef FEATURE_READYTORUN
                    case CORINFO_FIELD_INSTANCE_WITH_BASE:
#endif
                    {
                        bool mayOverlap =
                            StructHasOverlappingFields(info.compCompHnd->getClassAttribs(resolvedToken.hClass));

                        if (expandAddrInline)
                        {
                            if (obj->IsLclVarAddr())
                            {
                                lvaGetDesc(obj->AsLclFld())->lvFieldAccessed = true;
                            }
                            // When the offset is small enough, expand the address inline
                            // as ADD(obj, offset). The null check will happen as part of
                            // the store itself.
                            FieldSeq* fieldSeq = nullptr;
                            if (obj->TypeIs(TYP_REF) && !mayOverlap)
                            {
                                fieldSeq = GetFieldSeqStore()->Create(resolvedToken.hField, fieldInfo.offset,
                                                                      FieldSeq::FieldKind::Instance);
                            }

                            if (codeAddr == soaStoreToken || codeAddr == soaSecondStoreToken)
                            {
                                op1 = obj;
                                if (codeAddr == soaStoreToken)
                                    soaStoreToken = nullptr;
                                else
                                    soaSecondStoreToken = nullptr;
                            }
                            else if (fieldInfo.offset != 0)
                            {
                                if (obj->OperIs(GT_LCL_ADDR) &&
                                    IsValidLclAddr(obj->AsLclFld()->GetLclNum(),
                                                   obj->AsLclFld()->GetLclOffs() + fieldInfo.offset))
                                {
                                    obj->AsLclFld()->SetLclOffs(obj->AsLclFld()->GetLclOffs() + fieldInfo.offset);
                                    op1 = obj;
                                }
                                else
                                {
                                    var_types addrType = obj->TypeIs(TYP_I_IMPL) ? TYP_I_IMPL : TYP_BYREF;
                                    op1 =
                                        gtNewOperNode(GT_ADD, addrType, obj, gtNewIconNode(fieldInfo.offset, fieldSeq));

                                    if (obj->OperIsConst())
                                    {
                                        op1 = gtFoldExprConst(op1);
                                    }
                                }
                            }
                            else
                            {
                                op1 = obj;
                            }
                        }
                        else
                        {
                            op1 = gtNewFieldAddrNode(resolvedToken.hField, obj, fieldInfo.offset);

#ifdef FEATURE_READYTORUN
                            if (fieldInfo.fieldAccessor == CORINFO_FIELD_INSTANCE_WITH_BASE)
                            {
                                op1->AsFieldAddr()->gtFieldLookup = fieldInfo.fieldLookup;
                            }
#endif
                            op1->AsFieldAddr()->gtFldMayOverlap = mayOverlap;
                        }

                        if (compIsForInlining() &&
                            impInlineIsGuaranteedThisDerefBeforeAnySideEffects(op2, nullptr, obj,
                                                                               impInlineInfo->inlArgInfo))
                        {
                            impInlineInfo->thisDereferencedFirst = true;
                        }
                    }
                    break;
                    case CORINFO_FIELD_STATIC_TLS:
#ifdef TARGET_X86
                        // Legacy TLS access is implemented as intrinsic on x86 only.
                        op1 = gtNewFieldAddrNode(TYP_I_IMPL, resolvedToken.hField, nullptr, fieldInfo.offset);
                        op1->gtFlags |= GTF_FLD_TLS; // fgMorphExpandTlsField will handle the transformation.
                        break;
#else
                        fieldInfo.fieldAccessor = CORINFO_FIELD_STATIC_ADDR_HELPER;
                        FALLTHROUGH;
#endif
                    case CORINFO_FIELD_STATIC_ADDR_HELPER:
                    case CORINFO_FIELD_INSTANCE_HELPER:
                    case CORINFO_FIELD_INSTANCE_ADDR_HELPER:
                        op1 = gtNewRefCOMfield(obj, &resolvedToken, (CORINFO_ACCESS_FLAGS)aflags, &fieldInfo, lclTyp,
                                               op2);
                        goto SPILL_APPEND;

                    case CORINFO_FIELD_STATIC_TLS_MANAGED:
                        setMethodHasTlsFieldAccess();
                        FALLTHROUGH;
                    case CORINFO_FIELD_STATIC_ADDRESS:
                    case CORINFO_FIELD_STATIC_RVA_ADDRESS:
                    case CORINFO_FIELD_STATIC_SHARED_STATIC_HELPER:
                    case CORINFO_FIELD_STATIC_GENERICS_STATIC_HELPER:
                    case CORINFO_FIELD_STATIC_READYTORUN_HELPER:
                    case CORINFO_FIELD_STATIC_RELOCATABLE:
                        // Handled above
                        break;

                    default:
                        assert(!"Unexpected fieldAccessor");
                }

                    /* V4.0 allows stores of i4 constant values to i8 type vars when IL verifier is bypassed (full
                    trust apps). The reason this works is that JIT stores an i4 constant in GenTree union during
                    importation and reads from the union as if it were a long during code generation. Though this
                    can potentially read garbage, one can get lucky to have this working correctly.

                    This code pattern is generated by Dev10 MC++ compiler while storing to fields when compiled with
                    /O2 switch (default when compiling retail configs in Dev10) and a customer app has taken a
                    dependency on it. To be backward compatible, we will explicitly add an upward cast here so that
                    it works correctly always.

                    Note that this is limited to x86 alone as there is no back compat to be addressed for Arm JIT
                    for V4.0.
                    */

#ifndef TARGET_64BIT
                // In UWP6.0 and beyond (post-.NET Core 2.0), we decided to let this cast from int to long be
                // generated for ARM as well as x86, so the following IR will be accepted:
                // STMTx (IL 0x... ???)
                //   *  STORE_LCL_VAR long
                //   \--*  CNS_INT   int    2

                if ((lclTyp != op2->TypeGet()) && op2->OperIsConst() && varTypeIsIntOrI(op2->TypeGet()) &&
                    (lclTyp == TYP_LONG))
                {
                    op2 = gtNewCastNode(lclTyp, op2, false, lclTyp);
                }
#endif
                // Allow a downcast of op2 from TYP_I_IMPL into a 32-bit Int for x86 JIT compatibility.
                // Allow an upcast of op2 from a 32-bit Int into TYP_I_IMPL for x86 JIT compatibility.
                op2 = impImplicitIorI4Cast(op2, lclTyp);
                op2 = impImplicitR4orR8Cast(op2, lclTyp);

                // Currently, *all* TYP_REF statics are stored inside an "object[]" array that itself
                // resides on the managed heap, and so we can use an unchecked write barrier for this
                // store. Likewise if we're storing to a field of an on-heap object.
                if ((lclTyp == TYP_REF) &&
                    (((fieldInfo.fieldFlags & CORINFO_FLG_FIELD_STATIC) != 0) || obj->TypeIs(TYP_REF)))
                {
                    indirFlags |= GTF_IND_TGT_HEAP;
                }
                else if ((lclTyp == TYP_STRUCT) && (fieldInfo.structType != NO_CLASS_HANDLE) &&
                         eeIsByRefLike(fieldInfo.structType))
                {
                    // Field's type is a byref-like struct -> address is not on the heap.
                    indirFlags |= GTF_IND_TGT_NOT_HEAP;
                }
                else if ((fieldInfo.fieldFlags & CORINFO_FLG_FIELD_STATIC) == 0)
                {
                    // Field's owner is a byref-like struct and the field is not static -> address is not on the heap.
                    CORINFO_CLASS_HANDLE fldOwner = info.compCompHnd->getFieldClass(resolvedToken.hField);
                    if ((fldOwner != NO_CLASS_HANDLE) && eeIsByRefLike(fldOwner))
                    {
                        indirFlags |= GTF_IND_TGT_NOT_HEAP;
                    }
                }

                assert(varTypeIsI(op1));
                op1 = (lclTyp == TYP_STRUCT) ? gtNewStoreBlkNode(layout, op1, op2, indirFlags)->AsIndir()
                                             : gtNewStoreIndNode(lclTyp, op1, op2, indirFlags);
                impAnnotateFieldIndir(op1->AsIndir());

                if (varTypeIsStruct(op1))
                {
                    op1 = impStoreStruct(op1, CHECK_SPILL_ALL);
                }
                goto SPILL_APPEND;
            }

            case CEE_NEWARR:
            {

                /* Get the class type index operand */

                _impResolveToken(CORINFO_TOKENKIND_Newarr);

                JITDUMP(" %08X", resolvedToken.token);

                if (!IsAot())
                {
                    op1 = impTokenToHandle(&resolvedToken);
                    if (op1 == nullptr)
                    { // compDonotInline()
                        return;
                    }
                }

                tiRetVal = makeTypeInfo(resolvedToken.hClass);

                accessAllowedResult =
                    info.compCompHnd->canAccessClass(&resolvedToken, info.compMethodHnd, &calloutHelper);
                impHandleAccessAllowed(accessAllowedResult, &calloutHelper);

                /* Form the arglist: array class handle, size */
                op2 = impPopStack().val;
                assertImp(genActualTypeIsIntOrI(op2));

                // The array helper takes a native int for array length.
                // So if we have an int, explicitly extend it to be a native int.
                op2 = impImplicitIorI4Cast(op2, TYP_I_IMPL);

                bool isFrozenAllocator = false;
                // If we're jitting a static constructor and detect the following code pattern:
                //
                //  newarr
                //  stsfld
                //  ret
                //
                // we emit a "frozen" allocator for newarr to, hopefully, allocate that array on a frozen segment.
                // This is a very simple and conservative implementation targeting Array.Empty<T>()'s shape
                // Ideally, we want to be able to use frozen allocators more broadly, but such an analysis is
                // not trivial.
                //
                if (((info.compFlags & FLG_CCTOR) == FLG_CCTOR) &&
                    // Does VM allow us to use frozen allocators?
                    opts.jitFlags->IsSet(JitFlags::JIT_FLAG_FROZEN_ALLOC_ALLOWED))
                {
                    // Check next two opcodes (have to be STSFLD and RET)
                    const BYTE* nextOpcode1 = codeAddr + sizeof(mdToken);
                    const BYTE* nextOpcode2 = nextOpcode1 + sizeof(mdToken) + 1;
                    if ((nextOpcode2 < codeEndp) && (getU1LittleEndian(nextOpcode1) == CEE_STSFLD))
                    {
                        if (getU1LittleEndian(nextOpcode2) == CEE_RET)
                        {
                            // Check that the field is "static readonly", we don't want to waste memory
                            // for potentially mutable fields.
                            CORINFO_RESOLVED_TOKEN fldToken;
                            impResolveToken(nextOpcode1 + 1, &fldToken, CORINFO_TOKENKIND_Field);
                            CORINFO_FIELD_INFO fi;
                            eeGetFieldInfo(&fldToken, CORINFO_ACCESS_SET, &fi);
                            unsigned flagsToCheck = CORINFO_FLG_FIELD_STATIC | CORINFO_FLG_FIELD_FINAL;
                            if (((fi.fieldFlags & flagsToCheck) == flagsToCheck) && !eeIsSharedInst(info.compClassHnd))
                            {
#ifdef FEATURE_READYTORUN
                                if (IsAot())
                                {
                                    op1 = impTokenToHandle(&resolvedToken);
                                }
#endif
                                op1 = gtNewHelperCallNode(CORINFO_HELP_NEWARR_1_MAYBEFROZEN, TYP_REF, op1, op2);
                                isFrozenAllocator = true;
                            }
                        }
                    }
                }

#ifdef FEATURE_READYTORUN
                if (IsAot() && !isFrozenAllocator)
                {
                    helper                = CORINFO_HELP_READYTORUN_NEWARR_1;
                    op1                   = impReadyToRunHelperToTree(&resolvedToken, helper, TYP_REF, op2);
                    usingReadyToRunHelper = (op1 != nullptr);

                    if (!usingReadyToRunHelper)
                    {
                        // TODO: ReadyToRun: When generic dictionary lookups are necessary, replace the lookup call
                        // and the newarr call with a single call to a dynamic R2R cell that will:
                        //      1) Load the context
                        //      2) Perform the generic dictionary lookup and caching, and generate the appropriate stub
                        //      3) Allocate the new array
                        // Reason: performance (today, we'll always use the slow helper for the R2R generics case)

                        op1 = impTokenToHandle(&resolvedToken);
                        if (op1 == nullptr)
                        { // compDonotInline()
                            return;
                        }
                    }
                }

                if (!usingReadyToRunHelper && !isFrozenAllocator)
#endif
                {
                    /* Create a call to 'new' */
                    helper = info.compCompHnd->getNewArrHelper(resolvedToken.hClass);

                    // Note that this only works for shared generic code because the same helper is used for all
                    // reference array types
                    op1 = gtNewHelperCallNode(helper, TYP_REF, op1, op2);
                }

                op1->AsCall()->compileTimeHelperArgumentHandle = (CORINFO_GENERIC_HANDLE)resolvedToken.hClass;

                // Remember that this function contains 'new' of an SD array.
                optMethodFlags |= OMF_HAS_NEWARRAY;
                block->SetFlags(BBF_HAS_NEWARR);

                if (opts.OptimizationEnabled())
                {
                    // We assign the newly allocated object (by a GT_CALL to newarr node)
                    // to a temp. Note that the pattern "temp = allocArr" is required
                    // by ObjectAllocator phase to be able to determine newarr nodes
                    // without exhaustive walk over all expressions.
                    lclNum = lvaGrabTemp(true DEBUGARG("NewArr temp"));

                    impStoreToTemp(lclNum, op1, CHECK_SPILL_ALL);

                    assert(lvaTable[lclNum].lvSingleDef == 0);
                    lvaTable[lclNum].lvSingleDef = 1;
                    JITDUMP("Marked V%02u as a single def local\n", lclNum);
                    lvaSetClass(lclNum, resolvedToken.hClass, true /* is Exact */);

                    /* Push the result of the call on the stack */

                    impPushOnStack(gtNewLclvNode(lclNum, TYP_REF), tiRetVal);

#ifdef DEBUG
                    // Under SPMI, look up info we might ask for if we stack allocate this array,
                    // but only if we know the precise type
                    //
                    if (JitConfig.EnableExtraSuperPmiQueries() && !eeIsSharedInst(resolvedToken.hClass))
                    {
                        // Each query gets its own trap so that a failure of the first, which is
                        // the one an AOT compiler rejects for an out-of-bubble type, does not
                        // suppress the rest.
                        //
                        eeRunExtraSuperPmiQueries([&]() {
                            void* pEmbedClsHnd;
                            info.compCompHnd->embedClassHandle(resolvedToken.hClass, &pEmbedClsHnd);
                        });

                        CORINFO_CLASS_HANDLE elemClsHnd  = NO_CLASS_HANDLE;
                        CorInfoType          elemCorType = CORINFO_TYPE_UNDEF;
                        eeRunExtraSuperPmiQueries([&]() {
                            elemCorType = info.compCompHnd->getChildType(resolvedToken.hClass, &elemClsHnd);
                        });

                        // CORINFO_TYPE_VALUECLASS is the only type JITtype2varType maps to
                        // TYP_STRUCT. Test it directly, since JITtype2varType asserts if the
                        // query above was trapped and left elemCorType as CORINFO_TYPE_UNDEF.
                        //
                        if ((elemCorType == CORINFO_TYPE_VALUECLASS) && (elemClsHnd != NO_CLASS_HANDLE))
                        {
                            // JIT work, so deliberately not trapped. It can set compFloatingPointUsed
                            // via ClassLayout::Create -> impNormStructType, which would let the queries
                            // change codegen, so restore that. Note this cannot fully undo the layout
                            // being memoized, only the flag.
                            //
                            const bool savedFloatingPointUsed = compFloatingPointUsed;
                            typGetObjLayout(elemClsHnd);
                            compFloatingPointUsed = savedFloatingPointUsed;

                            eeRunExtraSuperPmiQueries([&]() {
                                info.compCompHnd->isValueClass(elemClsHnd);
                            });
                        }

                        eeRunExtraSuperPmiQueries([&]() {
                            // Deliberately not compGetHelperFtn, whose assert would be absorbed here.
                            if (info.compMatchedVM)
                            {
                                CORINFO_CONST_LOOKUP lookup;
                                info.compCompHnd->getHelperFtn(CORINFO_HELP_MEMZERO, &lookup);
                            }
                        });
                    }
#endif
                }
                else
                {
                    /* Push the result of the call on the stack */
                    impPushOnStack(op1, tiRetVal);
                }

                callTyp = TYP_REF;
            }
            break;

            case CEE_LOCALLOC:
                // We don't allow locallocs inside handlers
                if (block->hasHndIndex())
                {
                    BADCODE("Localloc can't be inside handler");
                }

                // Get the size to allocate

                op2 = impPopStack().val;
                assertImp(genActualTypeIsIntOrI(op2->gtType));

                if (stackState.esStackDepth != 0)
                {
                    BADCODE("Localloc can only be used when the stack is empty");
                }

                // If the localloc is not in a loop and its size is a small constant,
                // create a new block layout struct local var and return its address.
                {
                    bool convertedToLocal = false;

                    // Need to aggressively fold here, as even fixed-size locallocs
                    // will have casts in the way.
                    op2 = gtFoldExpr(op2);

                    if (op2->IsIntegralConst())
                    {
                        const ssize_t allocSize = op2->AsIntCon()->IconValue();

                        bool bbInALoop = impBlockIsInALoop(block);

                        if (allocSize == 0)
                        {
                            // Result is nullptr
                            JITDUMP("Converting stackalloc of 0 bytes to push null unmanaged pointer\n");
                            op1              = gtNewIconNode(0, TYP_I_IMPL);
                            convertedToLocal = true;
                        }
                        else if ((allocSize > 0) && !bbInALoop)
                        {
                            // Get the size threshold for local conversion
                            ssize_t maxSize = DEFAULT_MAX_LOCALLOC_TO_LOCAL_SIZE;

#ifdef DEBUG
                            // Optionally allow this to be modified
                            maxSize = JitConfig.JitStackAllocToLocalSize();
#endif // DEBUG

                            if (allocSize <= maxSize)
                            {
                                const unsigned stackallocAsLocal = lvaGrabTemp(false DEBUGARG("stackallocLocal"));
                                JITDUMP("Converting stackalloc of %zd bytes to new local V%02u\n", allocSize,
                                        stackallocAsLocal);
                                lvaSetStruct(stackallocAsLocal, typGetBlkLayout((unsigned)allocSize), false);
                                lvaTable[stackallocAsLocal].lvHasLdAddrOp    = true;
                                lvaTable[stackallocAsLocal].lvIsUnsafeBuffer = true;
                                op1                                          = gtNewLclVarAddrNode(stackallocAsLocal);
                                convertedToLocal                             = true;

                                if (compIsForInlining() && info.compInitMem && !impInlineRoot()->info.compInitMem)
                                {
                                    // Explicitly zero out the local if we're inlining a method with InitLocals into a
                                    // method without InitLocals.
                                    impStoreToTemp(stackallocAsLocal, gtNewIconNode(0), CHECK_SPILL_ALL);
                                }

                                // Request stack security for this method.
                                setNeedsGSSecurityCookie();
                            }
                        }
                    }

                    if (!convertedToLocal)
                    {
                        // Bail out if inlining and the localloc was not converted.
                        //
                        // Note we might consider allowing the inline, if the call
                        // site is not in a loop.
                        if (compIsForInlining())
                        {
                            InlineObservation obs = op2->IsIntegralConst()
                                                        ? InlineObservation::CALLEE_LOCALLOC_TOO_LARGE
                                                        : InlineObservation::CALLSITE_LOCALLOC_SIZE_UNKNOWN;
                            compInlineResult->NoteFatal(obs);
                            return;
                        }

                        op1 = gtNewOperNode(GT_LCLHEAP, TYP_I_IMPL, op2);
                        // We do not model stack overflow from localloc as an exception side effect,
                        // but the allocation must not be reordered with, or made to execute under a
                        // different condition than, the code around it: the dominating check is
                        // typically what bounds its size. Mark it as a call and global reference,
                        // much as is done for GT_KEEPALIVE.
                        // Obviously, we don't want locallocs to be CSE'd.
                        op1->gtFlags |= GTF_DONT_CSE | GTF_CALL | GTF_GLOB_REF;

                        // Request stack security for this method.
                        setNeedsGSSecurityCookie();

                        /* The FP register may not be back to the original value at the end
                           of the method, even if the frame size is 0, as localloc may
                           have modified it. So we will HAVE to reset it */
                        compLocallocUsed = true;
                    }
                    else
                    {
                        compLocallocOptimized = true;
                    }
                }

                impPushOnStack(op1, tiRetVal);
                break;

            case CEE_ISINST:
            {
                /* Get the type token */
                assertImp(sz == sizeof(unsigned));

                _impResolveToken(CORINFO_TOKENKIND_Casting);

                JITDUMP(" %08X", resolvedToken.token);

                if (!IsAot())
                {
                    op2 = impTokenToHandle(&resolvedToken);
                    if (op2 == nullptr)
                    { // compDonotInline()
                        return;
                    }
                }

                accessAllowedResult =
                    info.compCompHnd->canAccessClass(&resolvedToken, info.compMethodHnd, &calloutHelper);
                impHandleAccessAllowed(accessAllowedResult, &calloutHelper);

                op1 = impPopStack().val;

                GenTree* optTree = impOptimizeCastClassOrIsInst(op1, &resolvedToken, false);

                if (optTree != nullptr)
                {
                    impPushOnStack(optTree, tiRetVal);
                }
                else
                {

#ifdef FEATURE_READYTORUN
                    if (IsAot())
                    {
                        GenTreeCall* opLookup =
                            impReadyToRunHelperToTree(&resolvedToken, CORINFO_HELP_READYTORUN_ISINSTANCEOF, TYP_REF,
                                                      op1);
                        usingReadyToRunHelper = (opLookup != nullptr);
                        op1                   = (usingReadyToRunHelper ? opLookup : op1);

                        if (!usingReadyToRunHelper)
                        {
                            // TODO: ReadyToRun: When generic dictionary lookups are necessary, replace the lookup call
                            // and the isinstanceof_any call with a single call to a dynamic R2R cell that will:
                            //      1) Load the context
                            //      2) Perform the generic dictionary lookup and caching, and generate the appropriate
                            //      stub
                            //      3) Perform the 'is instance' check on the input object
                            // Reason: performance (today, we'll always use the slow helper for the R2R generics case)

                            op2 = impTokenToHandle(&resolvedToken);
                            if (op2 == nullptr)
                            { // compDonotInline()
                                return;
                            }
                        }
                    }

                    if (!usingReadyToRunHelper)
#endif
                    {
                        int  consumed     = 0;
                        bool booleanCheck = impMatchIsInstBooleanConversion(codeAddr + sz, codeEndp, &consumed);
                        op1 = impCastClassOrIsInstToTree(op1, op2, &resolvedToken, false, &booleanCheck, opcodeOffs);

                        if (booleanCheck)
                        {
                            sz += consumed;
                        }
                    }
                    if (compDonotInline())
                    {
                        return;
                    }

                    impPushOnStack(op1, tiRetVal);
                }
                break;
            }

            case CEE_REFANYVAL:
            {

                // get the class handle and make a ICON node out of it

                _impResolveToken(CORINFO_TOKENKIND_Class);

                JITDUMP(" %08X", resolvedToken.token);

                op2 = impTokenToHandle(&resolvedToken);
                if (op2 == nullptr)
                { // compDonotInline()
                    return;
                }

                op1 = impPopStack().val;
                // make certain it is normalized;
                op1 = impNormStructVal(op1, CHECK_SPILL_ALL);

                // Call helper GETREFANY(classHandle, op1);
                GenTreeCall* helperCall   = gtNewHelperCallNode(CORINFO_HELP_GETREFANY, TYP_BYREF);
                NewCallArg   clsHandleArg = NewCallArg::Primitive(op2);
                NewCallArg   typedRefArg  = NewCallArg::Struct(op1, TYP_STRUCT, typGetObjLayout(impGetRefAnyClass()));
                helperCall->gtArgs.PushFront(this, clsHandleArg, typedRefArg);
                helperCall->gtFlags |= (op1->gtFlags | op2->gtFlags) & GTF_ALL_EFFECT;
                op1 = helperCall;

                impPushOnStack(op1, tiRetVal);
                break;
            }
            case CEE_REFANYTYPE:
            {
                op1 = impPopStack().val;

                // Get the address of the refany
                GenTreeFlags indirFlags = GTF_EMPTY;
                op1 = impGetNodeAddr(op1, CHECK_SPILL_ALL, GTF_IND_MUST_PRESERVE_FLAGS, &indirFlags);

                // Fetch the type from the correct slot
                op1 = gtNewOperNode(GT_ADD, TYP_BYREF, op1,
                                    gtNewIconNode(OFFSETOF__CORINFO_TypedReference__type, TYP_I_IMPL));
                op1 = gtNewIndir(TYP_BYREF, op1, indirFlags);

                unsigned handleTemp = lvaGrabTemp(true DEBUGARG("spill result of REFANYTYPE for null check"));
                impStoreToTemp(handleTemp, op1, CHECK_SPILL_ALL);

                // Convert native TypeHandle to RuntimeTypeHandle.

                CORINFO_CLASS_HANDLE classHandle = impGetTypeHandleClass();

                GenTree* helperCall = gtNewHelperCallNode(CORINFO_HELP_TYPEHANDLE_TO_RUNTIMETYPEHANDLE, TYP_STRUCT,
                                                          gtNewLclVarNode(handleTemp, TYP_BYREF));
                // The handle struct is returned in register
                helperCall->AsCall()->gtReturnType = GetRuntimeHandleUnderlyingType();
                helperCall->AsCall()->gtRetClsHnd  = classHandle;
#if FEATURE_MULTIREG_RET
                helperCall->AsCall()->InitializeStructReturnType(this, classHandle,
                                                                 helperCall->AsCall()->GetUnmanagedCallConv());
#endif

                unsigned resultTmp = lvaGrabTemp(true DEBUGARG("result of REFANYTYPE"));
                lvaSetStruct(resultTmp, classHandle, false);

                GenTree* storeResult  = gtNewStoreLclVarNode(resultTmp, helperCall);
                GenTree* storeDefault = gtNewStoreLclVarNode(resultTmp, gtNewIconNode(0));

                // wrap helper call in inline null check, essentially
                //          (handle == 0) ? default(RuntimeTypeHandle) :
                //          CORINFO_HELP_TYPEHANDLE_TO_RUNTIMETYPEHANDLE(handle)
                GenTree* cond =
                    gtNewOperNode(GT_NE, TYP_INT, gtNewLclVarNode(handleTemp, TYP_BYREF), gtNewZeroConNode(TYP_BYREF));
                GenTreeQmark* qmark =
                    gtNewQmarkNode(TYP_VOID, cond, gtNewColonNode(TYP_VOID, storeResult, storeDefault));

                // Struct QMARKs should be expanded early since physical promotion does not support decomposing struct
                // stores inside QMARK arms. REFANYTYPE is uncommon, so early expansion is acceptable.
                optMethodFlags |= OMF_HAS_EARLY_QMARKS;
                qmark->SetEarlyExpandableQmark();

                impAppendTree(qmark, CHECK_SPILL_ALL, impCurStmtDI);
                op1 = gtNewLclVarNode(resultTmp, TYP_STRUCT);

                tiRetVal = typeInfo(TYP_STRUCT);
                impPushOnStack(op1, tiRetVal);
            }
            break;

            case CEE_LDTOKEN:
            {
                /* Get the Class index */
                assertImp(sz == sizeof(unsigned));
                lastLoadToken = codeAddr;
                _impResolveToken(CORINFO_TOKENKIND_Ldtoken);

                tokenType = info.compCompHnd->getTokenTypeAsHandle(&resolvedToken);

                op1 = impTokenToHandle(&resolvedToken);
                if (op1 == nullptr)
                { // compDonotInline()
                    return;
                }

                helper = CORINFO_HELP_TYPEHANDLE_TO_RUNTIMETYPEHANDLE;
                assert(resolvedToken.hClass != nullptr);

                if (resolvedToken.hMethod != nullptr)
                {
                    helper = CORINFO_HELP_METHODDESC_TO_STUBRUNTIMEMETHOD;
                }
                else if (resolvedToken.hField != nullptr)
                {
                    helper = CORINFO_HELP_FIELDDESC_TO_STUBRUNTIMEFIELD;
                }

                op1 = gtNewHelperCallNode(helper, TYP_STRUCT, op1);

                // The handle struct is returned in register and
                // it could be consumed both as `TYP_STRUCT` and `TYP_REF`.
                op1->AsCall()->gtReturnType = GetRuntimeHandleUnderlyingType();
#if FEATURE_MULTIREG_RET
                op1->AsCall()->InitializeStructReturnType(this, tokenType, op1->AsCall()->GetUnmanagedCallConv());
#endif
                op1->AsCall()->gtRetClsHnd = tokenType;

                tiRetVal = makeTypeInfo(tokenType);
                impPushOnStack(op1, tiRetVal);
            }
            break;

            case CEE_UNBOX:
            case CEE_UNBOX_ANY:
            {
                /* Get the Class index */
                assertImp(sz == sizeof(unsigned));

                _impResolveToken(CORINFO_TOKENKIND_Class);

                JITDUMP(" %08X", resolvedToken.token);

                bool runtimeLookup;
                op2 = impTokenToHandle(&resolvedToken, &runtimeLookup);
                if (op2 == nullptr)
                {
                    assert(compDonotInline());
                    return;
                }

                // Run this always so we can get access exceptions even with SkipVerification.
                accessAllowedResult =
                    info.compCompHnd->canAccessClass(&resolvedToken, info.compMethodHnd, &calloutHelper);
                impHandleAccessAllowed(accessAllowedResult, &calloutHelper);

                if (opcode == CEE_UNBOX_ANY && !eeIsValueClass(resolvedToken.hClass))
                {
                    JITDUMP("\n Importing UNBOX.ANY(refClass) as CASTCLASS\n");
                    op1 = impPopStack().val;
                    goto CASTCLASS;
                }

                /* Pop the object and create the unbox helper call */
                /* You might think that for UNBOX_ANY we need to push a different */
                /* (non-byref) type, but here we're making the tiRetVal that is used */
                /* for the intermediate pointer which we then transfer onto the BLK */
                /* instruction. BLK then creates the appropriate tiRetVal. */

                op1 = impPopStack().val;
                assertImp(op1->TypeIs(TYP_REF));

                helper = info.compCompHnd->getUnBoxHelper(resolvedToken.hClass);
                assert(helper == CORINFO_HELP_UNBOX || helper == CORINFO_HELP_UNBOX_NULLABLE);

                // Check legality and profitability of inline expansion for unboxing.
                const bool canExpandInline    = (helper == CORINFO_HELP_UNBOX);
                const bool shouldExpandInline = !compCurBB->isRunRarely() && opts.OptimizationEnabled();

                if (canExpandInline && shouldExpandInline)
                {
                    // See if we know anything about the type of op1, the object being unboxed.
                    bool                 isExact   = false;
                    bool                 isNonNull = false;
                    CORINFO_CLASS_HANDLE clsHnd    = gtGetClassHandle(op1, &isExact, &isNonNull);

                    // We can skip the "exact" bit here as we are comparing to a value class.
                    // compareTypesForEquality should bail on comparisons for shared value classes.
                    if (clsHnd != NO_CLASS_HANDLE)
                    {
                        const TypeCompareState compare =
                            info.compCompHnd->compareTypesForEquality(resolvedToken.hClass, clsHnd);

                        if (compare == TypeCompareState::Must)
                        {
                            JITDUMP("\nOptimizing %s (%s) -- type test will succeed\n",
                                    opcode == CEE_UNBOX ? "UNBOX" : "UNBOX.ANY", eeGetClassName(clsHnd));

                            // For UNBOX, null check (if necessary), and then leave the box payload byref on the stack.
                            if (opcode == CEE_UNBOX)
                            {
                                GenTree* cloneOperand;
                                op1 = impCloneExpr(op1, &cloneOperand, CHECK_SPILL_ALL,
                                                   nullptr DEBUGARG("optimized unbox clone"));

                                GenTree* boxPayloadOffset = gtNewIconNode(TARGET_POINTER_SIZE, TYP_I_IMPL);
                                GenTree* boxPayloadAddress =
                                    gtNewOperNode(GT_ADD, TYP_BYREF, cloneOperand, boxPayloadOffset);

                                GenTree* result;
                                if (fgAddrCouldBeNull(op1))
                                {
                                    GenTree* nullcheck = gtNewNullCheck(op1);
                                    // Add an ordering dependency between the null
                                    // check and forming the byref; the JIT assumes
                                    // in many places that the only legal null
                                    // byref is literally 0, and since the byref
                                    // leaks out here, we need to ensure it is
                                    // nullchecked.
                                    nullcheck->SetHasOrderingSideEffect();
                                    boxPayloadAddress->SetHasOrderingSideEffect();
                                    result = gtNewOperNode(GT_COMMA, TYP_BYREF, nullcheck, boxPayloadAddress);
                                }
                                else
                                {
                                    // We don't need a nullcheck if this is e.g. a preinitialized value
                                    result = boxPayloadAddress;
                                }
                                impPushOnStack(result, tiRetVal);
                                break;
                            }

                            // For UNBOX.ANY load the struct from the box payload byref (the load will nullcheck)
                            assert(opcode == CEE_UNBOX_ANY);
                            GenTree* boxPayloadOffset  = gtNewIconNode(TARGET_POINTER_SIZE, TYP_I_IMPL);
                            GenTree* boxPayloadAddress = gtNewOperNode(GT_ADD, TYP_BYREF, op1, boxPayloadOffset);
                            impPushOnStack(boxPayloadAddress, tiRetVal);
                            goto OBJ;
                        }
                        else
                        {
                            JITDUMP("\nUnable to optimize %s -- can't resolve type comparison\n",
                                    opcode == CEE_UNBOX ? "UNBOX" : "UNBOX.ANY");
                        }
                    }
                    else
                    {
                        JITDUMP("\nUnable to optimize %s -- class for [%06u] not known\n",
                                opcode == CEE_UNBOX ? "UNBOX" : "UNBOX.ANY", dspTreeID(op1));
                    }

                    JITDUMP("\n Importing %s as inline sequence\n", opcode == CEE_UNBOX ? "UNBOX" : "UNBOX.ANY");
                    // we are doing normal unboxing
                    // inline the common case of the unbox helper
                    // UNBOX(exp) morphs into
                    // clone = pop(exp);
                    // ((*clone == typeToken) ? nop : helper(clone, typeToken));
                    // push(clone + TARGET_POINTER_SIZE)
                    //
                    GenTree* cloneOperand;
                    op1 = impCloneExpr(op1, &cloneOperand, CHECK_SPILL_ALL, nullptr DEBUGARG("inline UNBOX clone1"));
                    op1 = gtNewMethodTableLookup(op1);

                    GenTree* condBox = gtNewOperNode(GT_EQ, TYP_INT, op1, op2);

                    op1 = impCloneExpr(cloneOperand, &cloneOperand, CHECK_SPILL_ALL,
                                       nullptr DEBUGARG("inline UNBOX clone2"));
                    op2 = impTokenToHandle(&resolvedToken);
                    if (op2 == nullptr)
                    { // compDonotInline()
                        return;
                    }
                    // The byref is formed from clone + TARGET_POINTER_SIZE below, so discard the
                    // helper result to keep the enclosing COLON/QMARK void.
                    op1 = gtUnusedValNode(gtNewHelperCallNode(helper, HelperUnboxDiscardedRetType, op2, op1));

                    op1 = new (this, GT_COLON) GenTreeColon(TYP_VOID, gtNewNothingNode(), op1);
                    op1 = gtNewQmarkNode(TYP_VOID, condBox, op1->AsColon());

                    // QMARK nodes cannot reside on the evaluation stack. Because there
                    // may be other trees on the evaluation stack that side-effect the
                    // sources of the UNBOX operation we must spill the stack.

                    impAppendTree(op1, CHECK_SPILL_ALL, impCurStmtDI);

                    // Create the address-expression to reference past the object header
                    // to the beginning of the value-type. Today this means adjusting
                    // past the base of the objects vtable field which is pointer sized.

                    op2 = gtNewIconNode(TARGET_POINTER_SIZE, TYP_I_IMPL);
                    op1 = gtNewOperNode(GT_ADD, TYP_BYREF, cloneOperand, op2);
                }
                else if (helper == CORINFO_HELP_UNBOX_NULLABLE)
                {
                    // op1 is the object being unboxed
                    // op2 is either a class handle node or a runtime lookup node (it's fine to reorder)
                    op1 = impInlineUnboxNullable(resolvedToken.hClass, op2, op1);
                }
                else
                {
                    // Don't optimize, just call the helper and be done with it
                    JITDUMP("\n Importing %s as helper call because %s\n", opcode == CEE_UNBOX ? "UNBOX" : "UNBOX.ANY",
                            canExpandInline ? "want smaller code or faster jitting" : "inline expansion not legal");

                    assert(helper == CORINFO_HELP_UNBOX);
                    op1 = gtNewHelperCallNode(helper, TYP_BYREF, op2, op1);
                }

                assert((helper == CORINFO_HELP_UNBOX && op1->TypeIs(TYP_BYREF)) || // Unbox helper returns a byref.
                       (helper == CORINFO_HELP_UNBOX_NULLABLE && op1->TypeIs(TYP_STRUCT)) // UnboxNullable helper
                                                                                          // returns a struct.
                );

                /*
                  ----------------------------------------------------------------------
                  | \ helper  |                         |                              |
                  |   \       |                         |                              |
                  |     \     | CORINFO_HELP_UNBOX      | CORINFO_HELP_UNBOX_NULLABLE  |
                  |       \   | (which returns a BYREF) | (which returns a STRUCT)     |                              |
                  | opcode  \ |                         |                              |
                  |---------------------------------------------------------------------
                  | UNBOX     | push the BYREF          | spill the STRUCT to a local, |
                  |           |                         | push the BYREF to this local |
                  |---------------------------------------------------------------------
                  | UNBOX_ANY | push a GT_BLK of        | push the STRUCT local        |
                  |           | the BYREF               |                              |
                  |---------------------------------------------------------------------
                */

                if (opcode == CEE_UNBOX)
                {
                    if (helper == CORINFO_HELP_UNBOX_NULLABLE)
                    {
                        // NOTE: what we do here doesn't comply with the ECMA spec, see
                        // https://github.com/dotnet/runtime/issues/86203#issuecomment-1546709542
                        // Although, now with escape analysis being enabled we can afford a temp GC alloc here?

                        // Unbox nullable helper returns a struct type.
                        // We need to spill it to a temp so than can take the address of it.
                        // Here we need unsafe value cls check, since the address of struct is taken to be used
                        // further along and potetially be exploitable.

                        // op1 is always a local, see code above for CORINFO_HELP_UNBOX_NULLABLE
                        op1 = gtNewLclVarAddrNode(op1->AsLclVar()->GetLclNum(), TYP_I_IMPL);
                    }
                }
                else
                {
                    assert(opcode == CEE_UNBOX_ANY);

                    if (helper == CORINFO_HELP_UNBOX)
                    {
                        // Normal unbox helper returns a TYP_BYREF.
                        impPushOnStack(op1, tiRetVal);
                        goto OBJ;
                    }

                    assert(helper == CORINFO_HELP_UNBOX_NULLABLE && "Make sure the helper is nullable!");

                    // If non register passable struct we have it materialized in the RetBuf.
                    assert(op1->TypeIs(TYP_STRUCT));
                    tiRetVal = makeTypeInfo(resolvedToken.hClass);
                }

                impPushOnStack(op1, tiRetVal);
            }
            break;

            case CEE_BOX:
            {
                /* Get the Class index */
                assertImp(sz == sizeof(unsigned));

                _impResolveToken(CORINFO_TOKENKIND_Box);

                JITDUMP(" %08X", resolvedToken.token);

                accessAllowedResult =
                    info.compCompHnd->canAccessClass(&resolvedToken, info.compMethodHnd, &calloutHelper);
                impHandleAccessAllowed(accessAllowedResult, &calloutHelper);

                // Note BOX can be used on things that are not value classes, in which
                // case we get a NOP.  However the verifier's view of the type on the
                // stack changes (in generic code a 'T' becomes a 'boxed T')
                if (!eeIsValueClass(resolvedToken.hClass))
                {
                    JITDUMP("\n Importing BOX(refClass) as NOP\n");
                    stackState.esStack[stackState.esStackDepth - 1].seTypeInfo = tiRetVal;
                    break;
                }

                bool isByRefLike = eeIsByRefLike(resolvedToken.hClass);
                if (isByRefLike)
                {
                    // For ByRefLike types we are required to either fold the
                    // recognized patterns in impBoxPatternMatch or otherwise
                    // throw InvalidProgramException at runtime. In either case
                    // we will need to spill side effects of the expression.
                    impSpillSideEffects(false, CHECK_SPILL_ALL DEBUGARG("Required for box of ByRefLike type"));
                }

                // Look ahead for box idioms
                int matched = impBoxPatternMatch(&resolvedToken, codeAddr + sz, codeEndp,
                                                 isByRefLike ? BoxPatterns::IsByRefLike : BoxPatterns::None);
                if (matched >= 0)
                {
                    // Skip the matched IL instructions
                    sz += matched;
                    break;
                }

                if (isByRefLike)
                {
                    // ByRefLike types are supported in boxing scenarios when the instruction can be elided
                    // due to a recognized pattern above. If the pattern is not recognized, the code is invalid.
                    BADCODE("ByRefLike types cannot be boxed");
                }
                else
                {
                    impImportAndPushBox(&resolvedToken);
                    if (compDonotInline())
                    {
                        return;
                    }
                }
            }
            break;

            case CEE_SIZEOF:

                /* Get the Class index */
                assertImp(sz == sizeof(unsigned));

                _impResolveToken(CORINFO_TOKENKIND_Class);

                JITDUMP(" %08X", resolvedToken.token);

                op1 = gtNewIconNode(info.compCompHnd->getClassSize(resolvedToken.hClass));
                impPushOnStack(op1, tiRetVal);
                break;

            case CEE_CASTCLASS:

                /* Get the Class index */

                assertImp(sz == sizeof(unsigned));

                _impResolveToken(CORINFO_TOKENKIND_Casting);

                JITDUMP(" %08X", resolvedToken.token);

                if (!IsAot())
                {
                    op2 = impTokenToHandle(&resolvedToken);
                    if (op2 == nullptr)
                    { // compDonotInline()
                        return;
                    }
                }

                accessAllowedResult =
                    info.compCompHnd->canAccessClass(&resolvedToken, info.compMethodHnd, &calloutHelper);
                impHandleAccessAllowed(accessAllowedResult, &calloutHelper);

                op1 = impPopStack().val;

            /* Pop the address and create the 'checked cast' helper call */

            // At this point we expect typeRef to contain the token, op1 to contain the value being cast,
            // and op2 to contain code that creates the type handle corresponding to typeRef
            CASTCLASS:
            {
                GenTree* optTree = impOptimizeCastClassOrIsInst(op1, &resolvedToken, true);

                if (optTree != nullptr)
                {
                    impPushOnStack(optTree, tiRetVal);
                }
                else
                {

#ifdef FEATURE_READYTORUN
                    if (IsAot())
                    {
                        GenTreeCall* opLookup =
                            impReadyToRunHelperToTree(&resolvedToken, CORINFO_HELP_READYTORUN_CHKCAST, TYP_REF, op1);
                        usingReadyToRunHelper = (opLookup != nullptr);
                        op1                   = (usingReadyToRunHelper ? opLookup : op1);

                        if (!usingReadyToRunHelper)
                        {
                            // TODO: ReadyToRun: When generic dictionary lookups are necessary, replace the lookup call
                            // and the chkcastany call with a single call to a dynamic R2R cell that will:
                            //      1) Load the context
                            //      2) Perform the generic dictionary lookup and caching, and generate the appropriate
                            //      stub
                            //      3) Check the object on the stack for the type-cast
                            // Reason: performance (today, we'll always use the slow helper for the R2R generics case)

                            op2 = impTokenToHandle(&resolvedToken);
                            if (op2 == nullptr)
                            { // compDonotInline()
                                return;
                            }
                        }
                    }

                    if (!usingReadyToRunHelper)
#endif
                    {
                        bool booleanCheck = false;
                        op1 = impCastClassOrIsInstToTree(op1, op2, &resolvedToken, true, &booleanCheck, opcodeOffs);
                    }
                    if (compDonotInline())
                    {
                        return;
                    }

                    /* Push the result back on the stack */
                    impPushOnStack(op1, tiRetVal);
                }
            }
            break;

            case CEE_THROW:

                if (!fgPgoSynthesized)
                {
                    // Any block with a throw is rarely executed.
                    block->bbSetRunRarely();
                }

                // Pop the exception object and create the 'throw' helper call
                op1 = gtNewHelperCallNode(CORINFO_HELP_THROW, TYP_VOID, impPopStack().val);

                // Fall through to clear out the eval stack.

            EVAL_APPEND:
                if (stackState.esStackDepth > 0)
                {
                    impEvalSideEffects();
                }

                assert(stackState.esStackDepth == 0);

                goto APPEND;

            case CEE_RETHROW:

                assert(!compIsForInlining());

                if (info.compXcptnsCount == 0)
                {
                    BADCODE("rethrow outside catch");
                }

                /* Create the 'rethrow' helper call */

                op1 = gtNewHelperCallNode(CORINFO_HELP_RETHROW, TYP_VOID);

                goto EVAL_APPEND;

            case CEE_INITOBJ:
            {
                assertImp(sz == sizeof(unsigned));

                _impResolveToken(CORINFO_TOKENKIND_Class);

                JITDUMP(" %08X", resolvedToken.token);

                const SoaRefOperand* destination = impStackTop().seTypeInfo.GetSoaRefOperand();
                if ((destination != nullptr) && (destination->elementClass == resolvedToken.hClass))
                {
                    impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("SoA row initialization"));
                    impPopStack();
                    unsigned zero = lvaGrabTemp(true DEBUGARG("SoA zero row"));
                    lvaSetStruct(zero, destination->elementClass, false);
                    impAppendTree(gtNewStoreLclVarNode(zero, gtNewIconNode(0)), CHECK_SPILL_ALL, impCurStmtDI);
                    const unsigned flags = info.compCompHnd->getClassAttribs(destination->elementClass);
                    impSoaArrayAccess(destination->elementClass, flags, gtNewLclvNode(destination->array, TYP_REF),
                                      gtNewLclvNode(destination->index, TYP_I_IMPL), gtNewLclvNode(zero, TYP_STRUCT),
                                      destination->raw);
                    break;
                }

                ClassLayout* layout;
                lclTyp = TypeHandleToVarType(resolvedToken.hClass, &layout);

                if (lclTyp != TYP_STRUCT)
                {
                    op2 = gtNewZeroConNode(lclTyp);
                    goto STIND_VALUE;
                }

                op1 = impPopStack().val;
                op2 = gtNewIconNode(0);
                op1 = gtNewStoreValueNode(layout, op1, op2);
                goto SPILL_APPEND;
            }

            case CEE_INITBLK:
            case CEE_CPBLK:
            {
                GenTreeFlags indirFlags = impPrefixFlagsToIndirFlags(prefixFlags);
                const bool   isVolatile = (indirFlags & GTF_IND_VOLATILE) != 0;
#ifndef TARGET_X86
                if (isVolatile && !impStackTop(0).val->IsCnsIntOrI())
                {
                    // We're going to emit a helper call surrounded by memory barriers, so we need to spill any side
                    // effects.
                    impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("spilling side-effects"));
                }
#endif

                op3 = gtFoldExpr(impPopStack().val); // Size
                op2 = gtFoldExpr(impPopStack().val); // Value / Src addr
                op1 = impPopStack().val;             // Dst addr

                if (op3->IsCnsIntOrI())
                {
                    if (op3->IsIntegralConst(0))
                    {
                        if ((op1->gtFlags & GTF_SIDE_EFFECT) != 0)
                        {
                            impAppendTree(gtUnusedValNode(op1), CHECK_SPILL_ALL, impCurStmtDI);
                        }

                        if ((op2->gtFlags & GTF_SIDE_EFFECT) != 0)
                        {
                            impAppendTree(gtUnusedValNode(op2), CHECK_SPILL_ALL, impCurStmtDI);
                        }

                        break;
                    }

                    ClassLayout* layout = typGetBlkLayout(static_cast<unsigned>(op3->AsIntConCommon()->IconValue()));

                    if (opcode == CEE_INITBLK)
                    {
                        if (!op2->IsIntegralConst(0))
                        {
                            op2 = gtNewOperNode(GT_INIT_VAL, TYP_INT, op2);
                        }
                    }
                    else
                    {
                        op2 = gtNewLoadValueNode(layout, op2, indirFlags);
                    }

                    op1 = gtNewStoreValueNode(layout, op1, op2, indirFlags);
                }
                else
                {
                    if (TARGET_POINTER_SIZE == 8)
                    {
                        // Cast size to TYP_LONG on 64-bit targets
                        op3 = gtNewCastNode(TYP_LONG, op3, /* fromUnsigned */ true, TYP_LONG);
                    }

                    GenTreeCall* call;
                    if (opcode == CEE_INITBLK)
                    {
                        // value is zero -> memzero, otherwise -> memset
                        if (op2->IsIntegralConst(0))
                        {
                            call = gtNewHelperCallNode(CORINFO_HELP_MEMZERO, TYP_VOID, op1, op3);
                        }
                        else
                        {
                            call = gtNewHelperCallNode(CORINFO_HELP_MEMSET, TYP_VOID, op1, op2, op3);
                        }
                    }
                    else
                    {
                        call = gtNewHelperCallNode(CORINFO_HELP_MEMCPY, TYP_VOID, op1, op2, op3);
                    }

                    if (isVolatile)
                    {
                        // Wrap with memory barriers: store-barrier + call + load-barrier
                        impAppendTree(gtNewMemoryBarrier(BARRIER_STORE_ONLY), CHECK_SPILL_ALL, impCurStmtDI);
                        impAppendTree(call, CHECK_SPILL_ALL, impCurStmtDI);
                        op1 = gtNewMemoryBarrier(BARRIER_LOAD_ONLY);
                    }
                    else
                    {
                        op1 = call;
                    }
                }
                goto SPILL_APPEND;
            }

            case CEE_CPOBJ:
            {
                assertImp(sz == sizeof(unsigned));

                _impResolveToken(CORINFO_TOKENKIND_Class);

                JITDUMP(" %08X", resolvedToken.token);

                ClassLayout* layout;
                lclTyp = TypeHandleToVarType(resolvedToken.hClass, &layout);

                if (lclTyp != TYP_STRUCT)
                {
                    op2 = impPopStack().val; // address to load from
                    op2 = gtNewIndir(lclTyp, op2);
                    goto STIND_VALUE;
                }

                op2 = impPopStack().val; // Src addr
                op1 = impPopStack().val; // Dest addr

                op2 = gtNewLoadValueNode(layout, op2);
                op1 = gtNewStoreValueNode(layout, op1, op2);
                goto SPILL_APPEND;
            }

            case CEE_STOBJ:
            {
                assertImp(sz == sizeof(unsigned));

                _impResolveToken(CORINFO_TOKENKIND_Class);

                JITDUMP(" %08X", resolvedToken.token);

                if (codeAddr == soaRefStoreToken)
                {
                    impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("SoA ref local row store"));
                    GenTree* value = impPopStack().val;
                    impPopStack(); // Placeholder for the logical destination.
                    impSoaArrayAccess(soaRefStore->elementClass, soaRefStore->flags, gtNewLclvNode(soaRefStore->array, TYP_REF),
                                      gtNewLclvNode(soaRefStore->index, TYP_I_IMPL), value, soaRefStore->raw);
                    soaRefStoreToken = nullptr;
                    break;
                }

                const SoaRefOperand* destination =
                    impStackHeight() >= 2 ? impStackTop(1).seTypeInfo.GetSoaRefOperand() : nullptr;
                if ((destination != nullptr) && (destination->elementClass == resolvedToken.hClass) &&
                    (prefixFlags == 0) && (impStackTop(0).seTypeInfo.GetSoaRefOperand() == nullptr))
                {
                    impSpillSideEffects(true, CHECK_SPILL_ALL DEBUGARG("SoA evaluation stack row store"));
                    GenTree* value = impPopStack().val;
                    impPopStack(1);
                    const unsigned flags = info.compCompHnd->getClassAttribs(destination->elementClass);
                    impSoaArrayAccess(destination->elementClass, flags, gtNewLclvNode(destination->array, TYP_REF),
                                      gtNewLclvNode(destination->index, TYP_I_IMPL), value, destination->raw);
                    break;
                }

                ClassLayout* layout;
                lclTyp = TypeHandleToVarType(resolvedToken.hClass, &layout);

                if (!varTypeIsStruct(lclTyp))
                {
                    goto STIND;
                }

                op2 = impPopStack().val; // Value
                op1 = impPopStack().val; // Ptr
                assertImp(varTypeIsStruct(op2));

                GenTreeFlags indirFlags = impPrefixFlagsToIndirFlags(prefixFlags);
                if (eeIsByRefLike(resolvedToken.hClass))
                {
                    indirFlags |= GTF_IND_TGT_NOT_HEAP;
                }

                op1 = gtNewStoreValueNode(layout, op1, op2, indirFlags);

                op1 = impStoreStruct(op1, CHECK_SPILL_ALL);
                goto SPILL_APPEND;
            }

            case CEE_MKREFANY:
            {
                assert(!compIsForInlining());

                assertImp(sz == sizeof(unsigned));

                _impResolveToken(CORINFO_TOKENKIND_Class);

                JITDUMP(" %08X", resolvedToken.token);

                op2 = impTokenToHandle(&resolvedToken);
                if (op2 == nullptr)
                { // compDonotInline()
                    return;
                }

                accessAllowedResult =
                    info.compCompHnd->canAccessClass(&resolvedToken, info.compMethodHnd, &calloutHelper);
                impHandleAccessAllowed(accessAllowedResult, &calloutHelper);

                op1 = impPopStack().val;

                // @SPECVIOLATION: TYP_INT should not be allowed here by a strict reading of the spec.
                // But JIT32 allowed it, so we continue to allow it.
                assertImp(op1->TypeIs(TYP_BYREF, TYP_I_IMPL, TYP_INT));

                unsigned refAnyLcl = lvaGrabTemp(false DEBUGARG("mkrefany temp"));
                lvaSetStruct(refAnyLcl, impGetRefAnyClass(), false);

                GenTree* storeData =
                    gtNewStoreLclFldNode(refAnyLcl, op1->TypeGet(), OFFSETOF__CORINFO_TypedReference__dataPtr, op1);
                GenTree* storeType =
                    gtNewStoreLclFldNode(refAnyLcl, op2->TypeGet(), OFFSETOF__CORINFO_TypedReference__type, op2);
                impAppendTree(storeData, CHECK_SPILL_ALL, impCurStmtDI);
                impAppendTree(storeType, CHECK_SPILL_ALL, impCurStmtDI);

                impPushOnStack(gtNewLclVarNode(refAnyLcl, TYP_STRUCT), makeTypeInfo(impGetRefAnyClass()));
                break;
            }

            case CEE_LDOBJ:
            {
                assertImp(sz == sizeof(unsigned));

                _impResolveToken(CORINFO_TOKENKIND_Class);

                JITDUMP(" %08X", resolvedToken.token);

            OBJ:
                if (const SoaRefOperand* row = impStackTop().seTypeInfo.GetSoaRefOperand())
                {
                    if ((row->elementClass == resolvedToken.hClass) && (prefixFlags == 0))
                    {
                        impPopStack(1);
                        const unsigned flags = info.compCompHnd->getClassAttribs(row->elementClass);
                        GenTree* value = impSoaArrayAccess(row->elementClass, flags, gtNewLclvNode(row->array, TYP_REF),
                                                          gtNewLclvNode(row->index, TYP_I_IMPL), nullptr, row->raw);
                        impPushOnStack(value, makeTypeInfo(row->elementClass));
                        break;
                    }
                }
                ClassLayout* layout;
                lclTyp   = TypeHandleToVarType(resolvedToken.hClass, &layout);
                tiRetVal = makeTypeInfo(resolvedToken.hClass);

                op1 = impPopStack().val;
                assertImp((genActualType(op1) == TYP_I_IMPL) || op1->TypeIs(TYP_BYREF));

#if defined(FEATURE_SIMD)
                if (varTypeIsSIMD(lclTyp))
                {
                    // We want to handle the general pattern of *(VectorN<T>*)(&lcl)
                    // so we can recognize it as a form of bitcasting and mark the
                    // underlying value to prevent its promotion. This is generally
                    // some form of `ldarga, conv.u, ldobj` in IL

                    GenTree* addr = op1->gtEffectiveVal();

                    if (addr->IsLclVarAddr())
                    {
                        LclVarDsc* lclVar = lvaGetDesc(addr->AsLclFld());

                        if ((lclVar->lvType == TYP_STRUCT) && (lclVar->lvExactSize() == genTypeSize(lclTyp)))
                        {
                            lclVar->lvIsBitcastToSimd = true;
                        }
                    }
                }
#endif // FEATURE_SIMD

                op1 = gtNewLoadValueNode(lclTyp, layout, op1, impPrefixFlagsToIndirFlags(prefixFlags));
                impPushOnStack(op1, tiRetVal);
                break;
            }

            case CEE_LDLEN:
                op1 = impPopStack().val;
                if (opts.OptimizationEnabled())
                {
                    /* Use GT_ARR_LENGTH operator so rng check opts see this */
                    GenTreeArrLen* arrLen = gtNewArrLen(TYP_INT, op1, OFFSETOF__CORINFO_Array__length);

                    op1 = arrLen;
                }
                else
                {
                    /* Create the expression "*(array_addr + ArrLenOffs)" */
                    op1 = gtNewOperNode(GT_ADD, TYP_BYREF, op1,
                                        gtNewIconNode(OFFSETOF__CORINFO_Array__length, TYP_I_IMPL));
                    op1 = gtNewIndir(TYP_INT, op1);
                }

                /* Push the result back on the stack */
                impPushOnStack(op1, tiRetVal);
                break;

            case CEE_BREAK:
                op1 = gtNewHelperCallNode(CORINFO_HELP_USER_BREAKPOINT, TYP_VOID);
                goto SPILL_APPEND;

            case CEE_NOP:
                if (opts.compDbgCode)
                {
                    op1 = new (this, GT_NO_OP) GenTree(GT_NO_OP, TYP_VOID);
                    goto SPILL_APPEND;
                }
                break;

                /******************************** NYI *******************************/

            case 0xCC:
#ifdef HOST_WINDOWS
                OutputDebugStringA("CLR: Invalid x86 breakpoint in IL stream\n");
#endif // HOST_WINDOWS
                FALLTHROUGH;

            case CEE_ILLEGAL:
            case CEE_MACRO_END:

            default:
                if (compIsForInlining())
                {
                    compInlineResult->NoteFatal(InlineObservation::CALLEE_COMPILATION_ERROR);
                    return;
                }

                BADCODE3("unknown opcode", ": %02X", (int)opcode);
        }

        codeAddr += sz;
        prevOpcode = opcode;

        prefixFlags = 0;
    }

    return;
#undef _impResolveToken
}

//------------------------------------------------------------------------
// impIsCovariantAwait:
//   Check for a Task<T>-returning call followed by AsyncHelpers.Await(Task),
//   whose folded async call result must be discarded.
//
// Arguments:
//   asyncVariantRetType - Return type of the async variant of the awaited call
//   awaitOffset         - IL offset of the call to the AsyncHelpers.Await method
//
// Returns:
//   True if the async variant returns a value but Await returns void.
//
bool Compiler::impIsCovariantAwait(CorInfoType asyncVariantRetType, IL_OFFSET awaitOffset)
{
    if (asyncVariantRetType == CORINFO_TYPE_VOID)
    {
        return false;
    }

    const BYTE* awaitTokenAddr = info.compCode + awaitOffset + 1;
    // In normal cases a Task<T>-returning function is followed by 'T AsyncHelpers.Await(Task<T>)'.
    // However, it is also legal IL to follow it up with 'void AsyncHelpers.Await(Task)'. Such IL may occur
    // in C# code like `await (Task)Foo()`.
    // In the latter case, the IL does not expect a pushed IL entry, but we are going to push one as part
    // of handling the call.
    // To differentiate the cases we can look for a MethodSpec token since that unequivocally means
    // 'T AsyncHelpers.Await(Task<T>)'; if not seen then this is the void overload and we know to discard
    // the additional IL entry.
    return TypeFromToken(getU4LittleEndian(awaitTokenAddr)) != mdtMethodSpec;
}

//------------------------------------------------------------------------
// impCheckOptimizeAwait:
//   Check if an await at a specified offset should be optimized.
//
// Arguments:
//   awaitOffset - The offset of the await
//
// Returns:
//     True if we should use the async variant.
//
bool Compiler::impCheckOptimizeAwait(IL_OFFSET awaitOffset)
{
#ifdef DEBUG
    static ConfigMethodRange s_jitOptimizeAwaitRange;
    s_jitOptimizeAwaitRange.EnsureInit(JitConfig.JitOptimizeAwaitRange());

    unsigned hash = impInlineRoot()->info.compMethodHash();
    hash          = ((hash << 5) + hash) ^ (compIsForInlining() ? compInlineContext->GetOrdinal() : 0);
    hash          = ((hash << 5) + hash) ^ awaitOffset;

    if ((JitConfig.JitAwaitHashBreak() != -1) && (hash == (unsigned)JitConfig.JitAwaitHashBreak()))
    {
        assert(!"JitAwaitHashBreak reached");
    }

    return s_jitOptimizeAwaitRange.Contains(hash);
#else
    return true;
#endif
}

//------------------------------------------------------------------------
// impCreateLocal: create a GT_LCL_VAR node to access a local that might need to be normalized on load
//
// Arguments:
//     lclNum -- The index into lvaTable
//     offset -- The offset to associate with the node
//
// Returns:
//     The node
//
GenTreeLclVar* Compiler::impCreateLocalNode(unsigned lclNum DEBUGARG(IL_OFFSET offset))
{
    var_types lclTyp;

    if (lvaTable[lclNum].lvNormalizeOnLoad())
    {
        lclTyp = lvaGetRealType(lclNum);
    }
    else
    {
        lclTyp = lvaGetActualType(lclNum);
    }

    return gtNewLclvNode(lclNum, lclTyp DEBUGARG(offset));
}

// Load a local/argument on the operand stack
// lclNum is an index into lvaTable *NOT* the arg/lcl index in the IL
void Compiler::impLoadVar(unsigned lclNum, IL_OFFSET offset)
{
    impPushOnStack(impCreateLocalNode(lclNum DEBUGARG(offset)), makeTypeInfoForLocal(lclNum));
}

// Load an argument on the operand stack
// Shared by the various CEE_LDARG opcodes
// ilArgNum is the argument index as specified in IL.
// It will be mapped to the correct lvaTable index
void Compiler::impLoadArg(unsigned ilArgNum, IL_OFFSET offset)
{
    if (compIsForInlining())
    {
        if (ilArgNum >= impInlineInfo->argCnt)
        {
            compInlineResult->NoteFatal(InlineObservation::CALLEE_BAD_ARGUMENT_NUMBER);
            return;
        }

        var_types type = impInlineInfo->lclVarInfo[ilArgNum].lclTypeInfo;
        typeInfo  tiRetVal;
        if (type == TYP_REF)
        {
            tiRetVal = typeInfo(impInlineInfo->lclVarInfo[ilArgNum].lclTypeHandle);
        }
        else
        {
            tiRetVal = typeInfo(type);
        }

        impPushOnStack(impInlineFetchArg(impInlineInfo->inlArgInfo[ilArgNum], impInlineInfo->lclVarInfo[ilArgNum]),
                       tiRetVal);
    }
    else
    {
        if (ilArgNum >= info.compILargsCount)
        {
            BADCODE("Bad IL");
        }

        unsigned lclNum = compMapILargNum(ilArgNum); // account for possible hidden param

        if (lclNum == info.compThisArg)
        {
            lclNum = lvaArg0Var;
        }

        impLoadVar(lclNum, offset);
    }
}

// Load a local on the operand stack
// Shared by the various CEE_LDLOC opcodes
// ilLclNum is the local index as specified in IL.
// It will be mapped to the correct lvaTable index
void Compiler::impLoadLoc(unsigned ilLclNum, IL_OFFSET offset)
{
    unsigned lclNum;
    if (compIsForInlining())
    {
        if (ilLclNum >= info.compMethodInfo->locals.numArgs)
        {
            compInlineResult->NoteFatal(InlineObservation::CALLEE_BAD_LOCAL_NUMBER);
            return;
        }

        // Have we allocated a temp for this local?
        lclNum = impInlineFetchLocal(ilLclNum DEBUGARG("Inline ldloc first use temp"));
    }
    else
    {
        if (ilLclNum >= info.compMethodInfo->locals.numArgs)
        {
            BADCODE("Bad IL");
        }

        lclNum = info.compArgsCount + ilLclNum;
    }

    impLoadVar(lclNum, offset);
}

//------------------------------------------------------------------------
// impStoreMultiRegValueToVar: ensure calls that return structs in multiple
//    registers return values to suitable temps.
//
// Arguments:
//     op -- call returning a struct in registers
//     hClass -- class handle for struct
//
// Returns:
//     Tree with reference to struct local to use as call return value.

GenTree* Compiler::impStoreMultiRegValueToVar(GenTree*                    op,
                                              CORINFO_CLASS_HANDLE hClass DEBUGARG(CorInfoCallConvExtension callConv))
{
    unsigned tmpNum = lvaGrabTemp(true DEBUGARG("Return value temp for multireg return"));
    lvaSetStruct(tmpNum, hClass, false);

    impStoreToTemp(tmpNum, op, CHECK_SPILL_ALL);

    LclVarDsc* varDsc = lvaGetDesc(tmpNum);

    varDsc->lvIsMultiRegRet = true;

    GenTreeLclVar* ret = gtNewLclvNode(tmpNum, varDsc->lvType);

    // TODO-1stClassStructs: Handle constant propagation and CSE-ing of multireg returns.
    ret->SetDoNotCSE();

    assert(IsMultiRegReturnedType(hClass, callConv) || op->IsMultiRegNode());

    return ret;
}

//------------------------------------------------------------------------
// impReturnInstruction: import a return or an explicit tail call
//
// Arguments:
//     prefixFlags -- active IL prefixes
//     opcode      -- [in, out] IL opcode
//
// Returns:
//     True if import was successful (may fail for some inlinees)
//
bool Compiler::impReturnInstruction(int prefixFlags, OPCODE& opcode)
{
    const bool isTailCall = (prefixFlags & PREFIX_TAILCALL) != 0;

#ifdef DEBUG
    // If we are importing an inlinee and have GC ref locals we always
    // need to have a spill temp for the return value.  This temp
    // should have been set up in advance, over in fgFindBasicBlocks.
    if (compIsForInlining() && impInlineInfo->HasGcRefLocals() && (info.compRetType != TYP_VOID))
    {
        assert(lvaInlineeReturnSpillTemp != BAD_VAR_NUM);
    }

    if (!compIsForInlining() && ((prefixFlags & (PREFIX_TAILCALL_EXPLICIT | PREFIX_TAILCALL_STRESS)) == 0) &&
        compStressCompile(STRESS_POISON_IMPLICIT_BYREFS, 25))
    {
        impPoisonImplicitByrefsBeforeReturn();
    }
#endif // DEBUG

    GenTree* op2 = nullptr;
    GenTree* op1 = nullptr;

    if (((prefixFlags & PREFIX_IS_ASYNC_VERSION_TAIL_AWAIT) == 0) && compIsAsyncVersion())
    {
        JITDUMP("\nWrapping return value in await\n");
        if (!impWrapTopOfStackInAwait())
        {
            return false;
        }
    }

    if (info.compRetType != TYP_VOID)
    {
        op2 = impPopStack().val;

        if (!compIsForInlining())
        {
            impBashVarAddrsToI(op2);
            op2 = impImplicitIorI4Cast(op2, info.compRetType);
            op2 = impImplicitR4orR8Cast(op2, info.compRetType);

            assertImp((genActualType(op2->TypeGet()) == genActualType(info.compRetType)) ||
                      (op2->TypeIs(TYP_I_IMPL) && (info.compRetType == TYP_BYREF)) ||
                      (op2->TypeIs(TYP_BYREF) && (info.compRetType == TYP_I_IMPL)) ||
                      (varTypeIsFloating(op2->gtType) && varTypeIsFloating(info.compRetType)) ||
                      (varTypeIsStruct(op2) && varTypeIsStruct(info.compRetType)));

#ifdef DEBUG
            if (!isTailCall && opts.compGcChecks && (info.compRetType == TYP_REF))
            {
                // DDB 3483  : JIT Stress: early termination of GC ref's life time in exception code path
                // VSW 440513: Incorrect gcinfo on the return value under DOTNET_JitGCChecks=1 for methods with
                // one-return BB.

                assert(op2->TypeIs(TYP_REF));

                // confirm that the argument is a GC pointer (for debugging (GC stress))
                op2 = gtNewHelperCallNode(CORINFO_HELP_CHECK_OBJ, TYP_REF, op2);

                if (verbose)
                {
                    printf("\ncompGcChecks tree:\n");
                    gtDispTree(op2);
                }
            }
#endif
        }
        else
        {
            if (stackState.esStackDepth != 0)
            {
                assert(compIsForInlining());
                JITDUMP("CALLSITE_COMPILATION_ERROR: inlinee's stack is not empty.");
                compInlineResult->NoteFatal(InlineObservation::CALLSITE_COMPILATION_ERROR);
                return false;
            }

#ifdef DEBUG
            if (verbose)
            {
                printf("\n\n    Inlinee Return expression (before normalization)  =>\n");
                gtDispTree(op2);
            }
#endif

            InlineCandidateInfo* inlCandInfo = impInlineInfo->inlineCandidateInfo;
            GenTreeRetExpr*      inlRetExpr  = inlCandInfo->retExpr;
            // Make sure the type matches the original call.

            var_types returnType       = genActualType(op2->gtType);
            var_types originalCallType = genActualType(JITtype2varType(inlCandInfo->methInfo.args.retType));
            if ((returnType != originalCallType) && (originalCallType == TYP_STRUCT))
            {
                originalCallType = impNormStructType(inlCandInfo->methInfo.args.retTypeClass);
            }

            if (returnType != originalCallType)
            {
                // Allow TYP_BYREF to be returned as TYP_I_IMPL and vice versa.
                if (((returnType == TYP_BYREF) && (originalCallType == TYP_I_IMPL)) ||
                    ((returnType == TYP_I_IMPL) && (originalCallType == TYP_BYREF)))
                {
                    JITDUMP("Allowing return type mismatch: have %s, needed %s\n", varTypeName(returnType),
                            varTypeName(originalCallType));
                }
                else
                {
                    JITDUMP("Return type mismatch: have %s, needed %s\n", varTypeName(returnType),
                            varTypeName(originalCallType));
                    compInlineResult->NoteFatal(InlineObservation::CALLSITE_RETURN_TYPE_MISMATCH);
                    return false;
                }
            }

            // Below, we are going to set impInlineInfo->retExpr to the tree with the return
            // expression. At this point, retExpr could already be set if there are multiple
            // return blocks (meaning fgNeedReturnSpillTemp() == true) and one of
            // the other blocks already set it. If there is only a single return block,
            // retExpr shouldn't be set. However, this is not true if we reimport a block
            // with a return. In that case, retExpr will be set, then the block will be
            // reimported, but retExpr won't get cleared as part of setting the block to
            // be reimported. The reimported retExpr value should be the same, so even if
            // we don't unconditionally overwrite it, it shouldn't matter.
            if (info.compRetNativeType != TYP_STRUCT)
            {
                // compRetNativeType is not TYP_STRUCT.
                // This implies it could be either a scalar type or SIMD vector type or
                // a struct type that can be normalized to a scalar type.

                if (varTypeIsStruct(info.compRetType))
                {
                    noway_assert(info.compRetBuffArg == BAD_VAR_NUM);
                    // Handle calls with "fake" return buffers.
                    op2 = impFixupStructReturnType(op2);
                }
                else
                {
                    // Do we have to normalize?
                    var_types fncRealRetType = JITtype2varType(info.compMethodInfo->args.retType);
                    // For RET_EXPR get the type info from the call. Regardless
                    // of whether it ends up inlined or not normalization will
                    // happen as part of that function's codegen.
                    GenTree* returnedTree = op2->OperIs(GT_RET_EXPR) ? op2->AsRetExpr()->gtInlineCandidate : op2;
                    if ((varTypeIsSmall(returnedTree->TypeGet()) || varTypeIsSmall(fncRealRetType)) &&
                        fgCastNeeded(returnedTree, fncRealRetType))
                    {
                        // Small-typed return values are normalized by the callee
                        op2 = gtNewCastNode(TYP_INT, op2, false, fncRealRetType);
                    }
                }

                // If the call we're inlining was flagged as part of an enumerator
                // GDV, and we're replacing it with another call, flag that call instead.
                //
                // This handles cases like ReadOnlyArray where GetEnumerator is
                // expressed via another GetEnumerator call.
                //
                if ((info.compRetType == TYP_REF) && hasImpEnumeratorGdvLocalMap())
                {
                    GenTree* const                     origCall      = impInlineInfo->iciCall;
                    Compiler::NodeToUnsignedMap* const map           = getImpEnumeratorGdvLocalMap();
                    unsigned                           enumeratorLcl = BAD_VAR_NUM;

                    if (map->Lookup(origCall, &enumeratorLcl))
                    {
                        GenTree* returnValue = op2;
                        if (returnValue->OperIs(GT_RET_EXPR))
                        {
                            returnValue = returnValue->AsRetExpr()->gtInlineCandidate;
                        }

                        if (returnValue->IsCall())
                        {
                            JITDUMP("Flagging [%06u] for enumerator cloning via V%02u\n", dspTreeID(returnValue),
                                    enumeratorLcl);

                            map->Remove(origCall);
                            map->Set(returnValue, enumeratorLcl);
                        }
                    }
                }

                if (fgNeedReturnSpillTemp())
                {
                    assert(info.compRetNativeType != TYP_VOID);

                    // If this method returns a ref type, track the actual types seen in the returns.
                    if (info.compRetType == TYP_REF)
                    {
                        bool                 isExact      = false;
                        bool                 isNonNull    = false;
                        CORINFO_CLASS_HANDLE returnClsHnd = gtGetClassHandle(op2, &isExact, &isNonNull);

                        if (inlRetExpr->gtSubstExpr == nullptr)
                        {
                            // This is the first return, so best known type is the type
                            // of this return value.
                            impInlineInfo->retExprClassHnd        = returnClsHnd;
                            impInlineInfo->retExprClassHndIsExact = isExact;
                        }
                        else
                        {
                            if (impInlineInfo->retExprClassHnd != returnClsHnd)
                            {
                                // This return site type differs from earlier seen sites,
                                // so reset the info and we'll fall back to using the method's
                                // declared return type for the return spill temp.
                                impInlineInfo->retExprClassHnd        = nullptr;
                                impInlineInfo->retExprClassHndIsExact = false;
                            }
                            else
                            {
                                // Same return type, but we may need to update exactness.
                                impInlineInfo->retExprClassHndIsExact &= isExact;
                            }
                        }
                    }

                    impStoreToTemp(lvaInlineeReturnSpillTemp, op2, CHECK_SPILL_ALL);

                    var_types lclRetType = lvaGetDesc(lvaInlineeReturnSpillTemp)->lvType;
                    GenTree*  tmpOp2     = gtNewLclvNode(lvaInlineeReturnSpillTemp, lclRetType);

                    op2 = tmpOp2;
#ifdef DEBUG
                    if (inlRetExpr->gtSubstExpr != nullptr)
                    {
                        // Some other block(s) have seen the CEE_RET first.
                        // Better they spilled to the same temp.
                        assert(inlRetExpr->gtSubstExpr->OperIs(GT_LCL_VAR));
                        assert(inlRetExpr->gtSubstExpr->AsLclVarCommon()->GetLclNum() ==
                               op2->AsLclVarCommon()->GetLclNum());
                    }
#endif
                }

#ifdef DEBUG
                if (verbose)
                {
                    printf("\n\n    Inlinee Return expression (after normalization) =>\n");
                    gtDispTree(op2);
                }
#endif

                // Report the return expression
                inlRetExpr->gtSubstExpr = op2;
            }
            else
            {
                // compRetNativeType is TYP_STRUCT.
                // This implies that struct return via RetBuf arg or multi-reg struct return.

                GenTreeCall* iciCall = impInlineInfo->iciCall->AsCall();

                // Assign the inlinee return into a spill temp.
                if (fgNeedReturnSpillTemp())
                {
                    // in this case we have to insert multiple struct copies to the temp
                    // and the retexpr is just the temp.
                    assert(info.compRetNativeType != TYP_VOID);

                    impStoreToTemp(lvaInlineeReturnSpillTemp, op2, CHECK_SPILL_ALL);
                }

                if (compMethodReturnsMultiRegRetType())
                {
                    assert(!iciCall->ShouldHaveRetBufArg());

                    if (fgNeedReturnSpillTemp())
                    {
                        if (inlRetExpr->gtSubstExpr == nullptr)
                        {
                            // The inlinee compiler has figured out the type of the temp already. Use it here.
                            inlRetExpr->gtSubstExpr =
                                gtNewLclvNode(lvaInlineeReturnSpillTemp, lvaTable[lvaInlineeReturnSpillTemp].lvType);
                        }
                    }
                    else
                    {
                        inlRetExpr->gtSubstExpr = op2;
                    }
                }
                else // The struct was to be returned via a return buffer.
                {
                    assert(iciCall->gtArgs.HasRetBuffer());
                    GenTree* dest = gtCloneExpr(iciCall->gtArgs.GetRetBufferArg()->GetEarlyNode());

                    if (fgNeedReturnSpillTemp())
                    {
                        // If this is the first return we have seen set the retExpr.
                        if (inlRetExpr->gtSubstExpr == nullptr)
                        {
                            inlRetExpr->gtSubstExpr =
                                impStoreStructPtr(dest, gtNewLclvNode(lvaInlineeReturnSpillTemp, info.compRetType),
                                                  CHECK_SPILL_ALL);
                        }
                    }
                    else
                    {
                        inlRetExpr->gtSubstExpr = impStoreStructPtr(dest, op2, CHECK_SPILL_ALL);
                    }
                }
            }

            // If gtSubstExpr is an arbitrary tree then we may need to
            // propagate mandatory "IR presence" flags to the BB it ends up in.
            inlRetExpr->gtSubstBB = fgNeedReturnSpillTemp() ? nullptr : compCurBB;
        }
    }

    if (compIsForInlining())
    {
        return true;
    }

    if (info.compRetBuffArg != BAD_VAR_NUM)
    {
        var_types retBuffType = lvaGetDesc(info.compRetBuffArg)->TypeGet();
        // Assign value to return buff (first param)
        GenTree* retBuffAddr =
            gtNewLclvNode(info.compRetBuffArg, retBuffType DEBUGARG(impCurStmtDI.GetLocation().GetOffset()));

        op2 = impStoreStructPtr(retBuffAddr, op2, CHECK_SPILL_ALL, GTF_IND_TGT_NOT_HEAP);
        impAppendTree(op2, CHECK_SPILL_NONE, impCurStmtDI);

        // There are cases where the address of the implicit RetBuf should be returned explicitly.
        //
        if (compMethodReturnsRetBufAddr())
        {
            op1 = gtNewOperNode(GT_RETURN, retBuffType, gtNewLclvNode(info.compRetBuffArg, retBuffType));
        }
        else
        {
            op1 = new (this, GT_RETURN) GenTreeOp(GT_RETURN, TYP_VOID);
        }
    }
    else if (varTypeIsStruct(info.compRetType))
    {
#if !FEATURE_MULTIREG_RET
        // For both ARM architectures the HFA native types are maintained as structs.
        // Also on System V AMD64 the multireg structs returns are also left as structs.
        noway_assert(info.compRetNativeType != TYP_STRUCT);
#endif
        op2 = impFixupStructReturnType(op2);
        op1 = gtNewOperNode(GT_RETURN, genActualType(info.compRetType), op2);
    }
    else if (info.compRetType != TYP_VOID)
    {
        op1 = gtNewOperNode(GT_RETURN, genActualType(info.compRetType), op2);
    }
    else
    {
        op1 = new (this, GT_RETURN) GenTreeOp(GT_RETURN, TYP_VOID);
    }

    // We must have imported a tailcall and jumped to RET
    if (isTailCall)
    {
        assert(stackState.esStackDepth == 0 && impOpcodeIsCallOpcode(opcode));

        opcode = CEE_RET; // To prevent trying to spill if CALL_SITE_BOUNDARIES
    }

    impAppendTree(op1, CHECK_SPILL_NONE, impCurStmtDI);
#ifdef DEBUG
    // Remember at which BC offset the tree was finished
    impNoteLastILoffs();
#endif
    return true;
}

//------------------------------------------------------------------------
// impDiscardTopOfStack:
//   Discard the top IL stack value while preserving its side effects.
//
void Compiler::impDiscardTopOfStack()
{
    GenTree* val = impPopStack().val;
    if ((val->gtFlags & GTF_SIDE_EFFECT) != 0)
    {
        if (varTypeIsStruct(val))
        {
            val = impNormStructVal(val, CHECK_SPILL_ALL);
        }

        impAppendTree(gtUnusedValNode(val), CHECK_SPILL_ALL, impCurStmtDI);
    }
}

//------------------------------------------------------------------------
// impWrapTopOfStackInAwait:
//   Wrap the value on the top of the stack in
//   AsyncHelpers.TransparentAwait.
//
// Returns:
//   True if successful. False if the EE could not create the call (only during
//   inlining), in which case inlining should be aborted.
//
// Remarks:
//   Async versions of non-async task-returning methods are compiled with the
//   exact same IL as the original method. This means the return value is
//   mistyped; the original IL returns a Task or ValueTask, but the runtime
//   async version expects to return the unwrapped result. This function
//   accomplishes the unwrapping by inserting an async call to
//   AsyncHelpers.TransparentAwait around the value on the top of the
//   stack.
//
bool Compiler::impWrapTopOfStackInAwait()
{
    if ((info.compFlags & CORINFO_FLG_SYNCH) != 0)
    {
        assert(!compIsForInlining());

        if (lvaMonAcquired == BAD_VAR_NUM)
        {
            lvaMonAcquired = lvaGrabTemp(true DEBUGARG("Synchronized method monitor acquired boolean"));
            lvaGetDesc(lvaMonAcquired)->lvType = TYP_I_IMPL;
        }

        GenTree* varAddrNode = gtNewLclVarAddrNode(lvaMonAcquired);
        GenTree* lockObject =
            info.compIsStatic ? fgGetCritSectOfStaticMethod() : gtNewLclvNode(info.compThisArg, TYP_REF);
        GenTree* exitMon = gtNewHelperCallNode(CORINFO_HELP_MON_EXIT, TYP_VOID, lockObject, varAddrNode);
        impAppendTree(exitMon, CHECK_SPILL_ALL, impCurStmtDI);

        // The fault handler must not release the monitor again if the await throws.
        impStoreToTemp(lvaMonAcquired, gtNewZeroConNode(TYP_I_IMPL), CHECK_SPILL_ALL);
    }

    if (impFoldAwaitedTopOfStack())
    {
        return true;
    }

    CORINFO_LOOKUP         instArgLookup;
    CORINFO_CONTEXT_HANDLE contextHandle;
    CORINFO_METHOD_HANDLE  awaitMethod =
        info.compCompHnd->getAwaitReturnCall(info.compMethodHnd, &contextHandle, &instArgLookup);

    CORINFO_SIG_INFO awaitSig;
    info.compCompHnd->getMethodSig(awaitMethod, &awaitSig);

    assert(awaitSig.isAsyncCall());

    var_types callRetType = JITtype2varType(awaitSig.retType);

    GenTreeCall* awaitCall = gtNewUserCallNode(awaitMethod, callRetType);

    CORINFO_CLASS_HANDLE taskTypeHnd;
    CorInfoType          taskType = strip(info.compCompHnd->getArgType(&awaitSig, awaitSig.args, &taskTypeHnd));

    GenTree*   awaitable   = impPopStack().val;
    var_types  taskJitType = JITtype2varType(taskType);
    NewCallArg taskArg;
    if (taskJitType == TYP_STRUCT)
    {
        awaitable = impNormStructVal(awaitable, CHECK_SPILL_ALL);
        taskArg   = NewCallArg::Struct(awaitable, TYP_STRUCT, typGetObjLayout(taskTypeHnd));
    }
    else
    {
        taskArg = NewCallArg::Primitive(awaitable, taskJitType);
    }

    awaitCall->gtArgs.PushFront(this, taskArg);
    awaitCall->gtFlags |= taskArg.Node->gtFlags & GTF_ALL_EFFECT;

    NewCallArg asyncContArg = NewCallArg::Primitive(gtNewNull()).WellKnown(WellKnownArg::AsyncContinuation);

    NewCallArg instArg;
    if (awaitSig.hasTypeArg())
    {
        GenTree* instArgTree = impLookupToTree(&instArgLookup, GTF_ICON_METHOD_HDL, awaitMethod);
        if (instArgTree == nullptr)
        {
            // Can fail if runtime lookup cannot be represented properly during inlining
            return false;
        }

        instArg = NewCallArg::Primitive(instArgTree).WellKnown(WellKnownArg::InstParam);
        awaitCall->gtFlags |= instArg.Node->gtFlags & GTF_ALL_EFFECT;
    }

    if (Target::g_tgtArgOrder == Target::ARG_ORDER_R2L)
    {
        awaitCall->gtArgs.PushFront(this, asyncContArg);

        if (awaitSig.hasTypeArg())
        {
            awaitCall->gtArgs.PushFront(this, instArg);
        }
    }
    else
    {
        awaitCall->gtArgs.PushBack(this, asyncContArg);

        if (awaitSig.hasTypeArg())
        {
            awaitCall->gtArgs.PushBack(this, instArg);
        }
    }

    CORINFO_CALL_INFO callInfo = {};
    callInfo.hMethod           = awaitMethod;
    callInfo.methodFlags       = info.compCompHnd->getMethodAttribs(awaitMethod);
    impMarkInlineCandidate(awaitCall, contextHandle, &callInfo, compInlineContext);

    GenTree* toPush = awaitCall;
    if (varTypeIsStruct(callRetType))
    {
        toPush = impFixupCallStructReturn(awaitCall, awaitSig.retTypeClass);
    }

    AsyncCallInfo* asyncInfo = new (this, CMK_Async) AsyncCallInfo;

    bool const hasContextHandling =
        compIsForInlining() &&
        (impInlineInfo->iciCall->gtArgs.FindWellKnownArg(WellKnownArg::AsyncResumedUse) != nullptr);

    if (!hasContextHandling)
    {
        asyncInfo->IsTailAwait = !compIsForInlining() || impInlineInfo->iciCall->GetAsyncInfo().IsTailAwait;

#if FEATURE_TAILCALL_OPT
        // We intentionally do not consult with the EE and canTailCall because
        // this is us introducing a call as an implementation detail and not a
        // user-introduced call.
        if (asyncInfo->IsTailAwait && opts.compTailCallOpt && opts.OptimizationEnabled())
        {
            awaitCall->gtCallMoreFlags |= GTF_CALL_M_IMPLICIT_TAILCALL;
        }
#endif

        awaitCall->SetIsAsync(asyncInfo);
    }
    else
    {
        // The await runs inside a frame that does context handling, either because we are
        // inlining into an async method or because a context-owning frame encloses this
        // one. Either way it is a proper async await and needs that frame's handling.
        assert(compIsForInlining() && impInlineInfo->iciCall->IsAsync());
        GenTreeCall* inlCall = impInlineInfo->iciCall;

        JITDUMP("Inheriting continuation handling %d from caller [%06u]\n",
                (unsigned)inlCall->GetAsyncInfo().ContinuationContextHandling, dspTreeID(inlCall));
        asyncInfo->ContinuationContextHandling = inlCall->GetAsyncInfo().ContinuationContextHandling;

        // Mark the call async first: inheriting the contexts also inherits the inlined
        // frame depth, which lives in the async call info.
        awaitCall->SetIsAsync(asyncInfo);
        impInheritAsyncContextsFromInliner(awaitCall);
    }

    if (awaitCall->IsInlineCandidate())
    {
        // The struct return fixup does not create a new node for inline
        // candidates, so 'toPush' is still the call itself.
        assert(toPush == awaitCall);

        // Make the call its own statement and hand back a GT_RET_EXPR (or
        // nothing for void) as the placeholder for the inliner.
        impAppendTree(awaitCall, CHECK_SPILL_ALL, impCurStmtDI, /* checkConsumedDebugInfo */ false);

        if (callRetType == TYP_VOID)
        {
            assert(info.compRetType == TYP_VOID);
            return true;
        }

        GenTreeRetExpr* retExpr = gtNewInlineCandidateReturnExpr(awaitCall, genActualType(awaitCall->TypeGet()));
        awaitCall->GetSingleInlineCandidateInfo()->retExpr = retExpr;
        toPush                                             = retExpr;
    }

    if (info.compRetType == TYP_VOID)
    {
        impAppendTree(toPush, CHECK_SPILL_ALL, impCurStmtDI);
    }
    else
    {
        impPushOnStack(toPush, makeTypeInfo(awaitSig.retType, awaitSig.retTypeClass));
    }
    return true;
}

//------------------------------------------------------------------------
// impFoldAwaitedTopOfStack:
//   Fold a few patterns where introducing a call to
//   AsyncHelpers.TransparentAwait is unnecessary.
//
// Returns:
//   True if the top of stack was folded and the importer stack was updated
//   appropriately.
//
// Remarks:
//   In async versions this folds these cases:
//
//   - return new ValueTask() (like ValueTask.CompletedTask)
//   - return default (ValueTask.CompletedTask)
//   - return new ValueTask<T>(value) (like ValueTask.FromResult)
//
//   We cannot represent these values as async variants, so we cannot fold them
//   in the simple intrinsic path where other cases like Task.FromResult and
//   ValueTask.FromResult are folded.
//
bool Compiler::impFoldAwaitedTopOfStack()
{
    if (!opts.Tier0OptimizationEnabled())
    {
        return false;
    }

    GenTree* value = impStackTop().val;
    if (!value->OperIsScalarLocal())
    {
        return false;
    }

    GenTreeLclVarCommon* valueLcl = value->AsLclVarCommon();

    Statement* lastStmt = impLastStmt;
    if (lastStmt == nullptr)
    {
        return false;
    }

    GenTree* lastTree = lastStmt->GetRootNode();
    // Look for a valueTask = 0 init, for "new ValueTask()" and "default" cases.
    if (lastTree->OperIs(GT_STORE_LCL_VAR))
    {
        GenTreeLclVarCommon* storeLcl = lastTree->AsLclVarCommon();
        if (storeLcl->GetLclNum() != valueLcl->GetLclNum())
        {
            return false;
        }

        if (!storeLcl->Data()->IsIntegralConst(0) || !storeLcl->Data()->TypeIs(TYP_INT))
        {
            return false;
        }

        impPopStack();
        if (info.compRetType == TYP_VOID)
        {
            lastTree->gtBashToNOP();
        }
        else if (info.compRetType != TYP_STRUCT)
        {
            impPushOnStack(gtNewZeroConNode(info.compRetType), typeInfo(info.compRetType));
            lastTree->gtBashToNOP();
        }
        else
        {
            unsigned returnLcl = lvaGrabTemp(true DEBUGARG("Return temp"));
            lvaSetStruct(returnLcl, info.compMethodInfo->args.retTypeClass, false);
            // Reuse the ValueTask zeroing
            lastTree->AsLclVar()->SetLclNum(returnLcl);
            impPushOnStack(gtNewLclVarNode(returnLcl),
                           makeTypeInfo(info.compMethodInfo->args.retType, info.compMethodInfo->args.retTypeClass));
        }

        JITDUMP("Optimized \"return new ValueTask()\" to return default\n");
        return true;
    }
    else if (lastTree->IsCall() &&
             lastTree->AsCall()->IsSpecialIntrinsic(this, NI_System_Threading_Tasks_ValueTask_1__ctor))
    {
        CallArg* thisArg = lastTree->AsCall()->gtArgs.GetThisArg();
        if (!thisArg->GetNode()->OperIs(GT_LCL_ADDR) ||
            (thisArg->GetNode()->AsLclVarCommon()->GetLclNum() != valueLcl->GetLclNum()))
        {
            return false;
        }

        CORINFO_SIG_INFO sig;
        info.compCompHnd->getMethodSig(lastTree->AsCall()->gtCallMethHnd, &sig);

        if (sig.numArgs != 1)
        {
            return false;
        }

        assert((sig.sigInst.classInstCount == 1) && (sig.sigInst.methInstCount == 0));
        CORINFO_CLASS_HANDLE paramClass = info.compCompHnd->getArgClass(&sig, sig.args);
        if (paramClass != sig.sigInst.classInst[0])
        {
            return false;
        }

        CallArg* valueArg = lastTree->AsCall()->gtArgs.GetUserArgByIndex(1);
        GenTree* value    = valueArg->GetNode();

        if (varTypeIsSmall(valueArg->GetSignatureType()) && fgCastNeeded(value, valueArg->GetSignatureType()))
        {
            value = gtNewCastNode(TYP_INT, value, false, valueArg->GetSignatureType());
        }

        StackEntry se = impPopStack();
        impPushOnStack(value, se.seTypeInfo);
        JITDUMP("Optimized \"return new ValueTask(value)\" to return value directly:\n");
        DISPTREE(value);

        // Finally remove the old constructor call, which is unneeded.
        lastTree->gtBashToNOP();
        return true;
    }

    return false;
}

#ifdef DEBUG
//------------------------------------------------------------------------
// impPoisonImplicitByrefsBeforeReturn:
//   Spill the stack and insert IR that poisons all implicit byrefs.
//
// Remarks:
//   The memory pointed to by implicit byrefs is owned by the callee but
//   usually exists on the caller's frame (or in GC-protected native memory for
//   some runtime invoke scenarios). This function helps catch situations where the caller
//   reads from the memory after the invocation, for example due to a bug in
//   the JIT's own last-use copy elision for implicit byrefs.
//
void Compiler::impPoisonImplicitByrefsBeforeReturn()
{
    bool spilled = false;
    for (unsigned lclNum = 0; lclNum < info.compArgsCount; lclNum++)
    {
        if (!lvaIsImplicitByRefLocal(lclNum))
        {
            continue;
        }

        compPoisoningAnyImplicitByrefs = true;

        if (!spilled)
        {
            for (unsigned level = 0; level < stackState.esStackDepth; level++)
            {
                impSpillStackEntry(level, BAD_VAR_NUM DEBUGARG(true) DEBUGARG("Stress poisoning byrefs before return"));
            }

            spilled = true;
        }

        LclVarDsc* dsc = lvaGetDesc(lclNum);
        // Be conservative about this local to ensure we do not eliminate the poisoning.
        lvaSetVarAddrExposed(lclNum, AddressExposedReason::STRESS_POISON_IMPLICIT_BYREFS);

        assert(varTypeIsStruct(dsc));
        ClassLayout* layout = dsc->GetLayout();
        assert(layout != nullptr);

        auto poisonBlock = [this, lclNum](unsigned start, unsigned count) {
            if (count <= 0)
            {
                return;
            }

            GenTree* initValue = gtNewOperNode(GT_INIT_VAL, TYP_INT, gtNewIconNode(0xcd));
            GenTree* store     = gtNewStoreLclFldNode(lclNum, TYP_STRUCT, typGetBlkLayout(count), start, initValue);
            impAppendTree(store, CHECK_SPILL_NONE, DebugInfo());
        };

        unsigned startOffs = 0;
        unsigned numSlots  = layout->GetSlotCount();
        for (unsigned curSlot = 0; curSlot < numSlots; curSlot++)
        {
            unsigned  offs  = curSlot * TARGET_POINTER_SIZE;
            var_types gcPtr = layout->GetGCPtrType(curSlot);
            if (!varTypeIsGC(gcPtr))
            {
                continue;
            }

            poisonBlock(startOffs, offs - startOffs);

            GenTree* zeroField = gtNewStoreLclFldNode(lclNum, gcPtr, offs, gtNewZeroConNode(gcPtr));
            impAppendTree(zeroField, CHECK_SPILL_NONE, DebugInfo());

            startOffs = offs + TARGET_POINTER_SIZE;
        }

        assert(startOffs <= lvaLclExactSize(lclNum));
        poisonBlock(startOffs, lvaLclExactSize(lclNum) - startOffs);
    }
}
#endif

/*****************************************************************************
 *  Mark the block as unimported.
 *  Note that the caller is responsible for calling impImportBlockPending(),
 *  with the appropriate stack-state
 */

inline void Compiler::impReimportMarkBlock(BasicBlock* block)
{
#ifdef DEBUG
    if (verbose && block->HasFlag(BBF_IMPORTED))
    {
        printf("\n" FMT_BB " will be reimported\n", block->bbNum);
    }
#endif

    // We shouldn't be re-importing one of these special blocks.
    assert(!block->KindIs(BBJ_CALLFINALLYRET));

    if (block->isBBCallFinallyPair())
    {
        // If we're going to re-import a BBJ_CALLFINALLY that has a paired BBJ_CALLFINALLYRET,
        // remove the BBJ_CALLFINALLYRET.
        BasicBlock* const leaveBlock = block->Next();
        fgPrepareCallFinallyRetForRemoval(leaveBlock);
        fgRemoveBlock(leaveBlock, /* unreachable */ true);

        // The above code marked the BBJ_CALLFINALLY as retless. Remove that.
        block->RemoveFlags(BBF_RETLESS_CALL);
    }

    block->RemoveFlags(BBF_IMPORTED);
}

void Compiler::impVerifyEHBlock(BasicBlock* block)
{
    assert(block->hasTryIndex());
    assert(!compIsForInlining() || opts.compInlineMethodsWithEH);

    unsigned  tryIndex = block->getTryIndex();
    EHblkDsc* HBtab    = ehGetDsc(tryIndex);

    if (bbIsTryBeg(block) && (block->bbStackDepthOnEntry() != 0))
    {
        BADCODE("Evaluation stack must be empty on entry into a try block");
    }

    // Save the stack contents, we'll need to restore it later
    //
    SavedStack blockState;
    impSaveStackState(&blockState, false);

    while (HBtab != nullptr)
    {
        // Recursively process the handler block, if we haven't already done so.
        BasicBlock* hndBegBB = HBtab->ebdHndBeg;

        if (!hndBegBB->HasFlag(BBF_IMPORTED) && (impGetPendingBlockMember(hndBegBB) == 0))
        {
            //  Construct the proper verification stack state
            //   either empty or one that contains just
            //   the Exception Object that we are dealing with
            //
            stackState.esStackDepth = 0;

            if (handlerGetsXcptnObj(hndBegBB->GetCatchType()))
            {
                CORINFO_CLASS_HANDLE clsHnd;

                if (HBtab->HasFilter())
                {
                    clsHnd = impGetObjectClass();
                }
                else
                {
                    CORINFO_RESOLVED_TOKEN resolvedToken;

                    resolvedToken.tokenContext = impTokenLookupContextHandle;
                    resolvedToken.tokenScope   = info.compScopeHnd;
                    resolvedToken.token        = HBtab->ebdTyp;
                    resolvedToken.tokenType    = CORINFO_TOKENKIND_Class;
                    info.compCompHnd->resolveToken(&resolvedToken);

                    clsHnd = resolvedToken.hClass;
                }

                // push catch arg the stack, spill to a temp if necessary
                // Note: can update HBtab->ebdHndBeg!
                hndBegBB = impPushCatchArgOnStack(hndBegBB, clsHnd, false);
            }

            // Queue up the handler for importing
            //
            impImportBlockPending(hndBegBB);
        }

        // Process the filter block, if we haven't already done so.
        if (HBtab->HasFilter())
        {
            BasicBlock* filterBB = HBtab->ebdFilter;

            if (!filterBB->HasFlag(BBF_IMPORTED) && (impGetPendingBlockMember(filterBB) == 0))
            {
                stackState.esStackDepth = 0;

                // push catch arg the stack, spill to a temp if necessary
                // Note: can update HBtab->ebdFilter!
                const bool isSingleBlockFilter = (filterBB->NextIs(hndBegBB));
                filterBB = impPushCatchArgOnStack(filterBB, impGetObjectClass(), isSingleBlockFilter);

                impImportBlockPending(filterBB);
            }
        }

        // Now process our enclosing try index (if any)
        //
        tryIndex = HBtab->ebdEnclosingTryIndex;
        if (tryIndex == EHblkDsc::NO_ENCLOSING_INDEX)
        {
            HBtab = nullptr;
        }
        else
        {
            HBtab = ehGetDsc(tryIndex);
        }
    }

    // Restore the stack contents
    impRestoreStackState(&blockState);
}

//***************************************************************
// Import the instructions for the given basic block.  Perform
// verification, throwing an exception on failure.  Push any successor blocks that are enabled for the first
// time, or whose verification pre-state is changed.
void Compiler::impImportBlock(BasicBlock* block, SoaRefLocal* soaRefs, SoaSpillMap& soaSpills, bool hasSoaLdelema)
{
    // BBF_INTERNAL blocks only exist during importation due to EH canonicalization. We need to
    // handle them specially. In particular, there is no IL to import for them, but we do need
    // to mark them as imported and put their successors on the pending import list.
    if (block->HasFlag(BBF_INTERNAL))
    {
        JITDUMP("Marking BBF_INTERNAL block " FMT_BB " as BBF_IMPORTED\n", block->bbNum);
        block->SetFlags(BBF_IMPORTED);

        for (BasicBlock* const succBlock : block->Succs())
        {
            impImportBlockPending(succBlock);
        }

        return;
    }

    bool markImport;

    assert(block);

    /* Make the block globally available */

    compCurBB = block;

#ifdef DEBUG
    /* Initialize the debug variables */
    impCurOpcName = "unknown";
    impCurOpcOffs = block->bbCodeOffs;
#endif

    /* Set the current stack state to the merged result */
    resetCurrentState(block, &stackState);

    if (block->hasTryIndex())
    {
        impVerifyEHBlock(block);
    }

    if (block->bbStkTempsIn != NO_BASE_TMP)
    {
        for (unsigned level = 0; level < stackState.esStackDepth; level++)
        {
            SoaRefOperand* operand;
            if (soaSpills.Lookup(block->bbStkTempsIn + level, &operand))
            {
                StackEntry& entry = stackState.esStack[level];
                entry.seTypeInfo = typeInfo(operand);
                entry.val = gtNewMustThrowException(CORINFO_HELP_THROW_PLATFORM_NOT_SUPPORTED, TYP_BYREF, nullptr);
            }
        }
    }

    // Now walk the code and import the IL into GenTrees.
    impImportBlockCode(block, soaRefs, hasSoaLdelema);

    if (compDonotInline())
    {
        return;
    }

    assert(!compDonotInline());

    markImport = false;

SPILLSTACK:

    unsigned    baseTmp             = NO_BASE_TMP; // input temps assigned to successor blocks
    bool        reimportSpillClique = false;
    BasicBlock* tgtBlock            = nullptr;

    /* If the stack is non-empty, we might have to spill its contents */

    if (stackState.esStackDepth != 0)
    {
        impBoxTemp = BAD_VAR_NUM; // if a box temp is used in a block that leaves something
                                  // on the stack, its lifetime is hard to determine, simply
                                  // don't reuse such temps.

        Statement* addStmt = nullptr;

        /* Do the successors of 'block' have any other predecessors ?
           We do not want to do some of the optimizations related to multiRef
           if we can reimport blocks */

        unsigned multRef = impCanReimport ? unsigned(~0) : 0;

        switch (block->GetKind())
        {
            case BBJ_COND:

                addStmt = impExtractLastStmt();

                assert(addStmt->GetRootNode()->OperIs(GT_JTRUE));

                /* Note if the next block has more than one ancestor */

                multRef |= block->GetFalseTarget()->bbRefs;

                /* Does the next block have temps assigned? */

                baseTmp  = block->GetFalseTarget()->bbStkTempsIn;
                tgtBlock = block->GetFalseTarget();

                if (baseTmp != NO_BASE_TMP)
                {
                    break;
                }

                /* Try the target of the jump then */

                multRef |= block->GetTrueTarget()->bbRefs;
                baseTmp  = block->GetTrueTarget()->bbStkTempsIn;
                tgtBlock = block->GetTrueTarget();
                break;

            case BBJ_ALWAYS:
                multRef |= block->GetTarget()->bbRefs;
                baseTmp  = block->GetTarget()->bbStkTempsIn;
                tgtBlock = block->GetTarget();
                break;

            case BBJ_SWITCH:
                addStmt = impExtractLastStmt();
                assert(addStmt->GetRootNode()->OperIs(GT_SWITCH));

                for (BasicBlock* const tgtBlock : block->SwitchSuccs())
                {
                    multRef |= tgtBlock->bbRefs;

                    // Thanks to spill cliques, we should have assigned all or none
                    assert((baseTmp == NO_BASE_TMP) || (baseTmp == tgtBlock->bbStkTempsIn));
                    baseTmp = tgtBlock->bbStkTempsIn;
                    if (multRef > 1)
                    {
                        break;
                    }
                }
                break;

            case BBJ_CALLFINALLY:
            case BBJ_EHCATCHRET:
            case BBJ_RETURN:
            case BBJ_EHFINALLYRET:
            case BBJ_EHFAULTRET:
            case BBJ_EHFILTERRET:
            case BBJ_THROW:
                BADCODE("can't have 'unreached' end of BB with non-empty stack");
                break;

            default:
                noway_assert(!"Unexpected bbKind");
                break;
        }

        assert(multRef >= 1);

        /* Do we have a base temp number? */

        bool newTemps = (baseTmp == NO_BASE_TMP);

        if (newTemps)
        {
            /* Grab enough temps for the whole stack */
            baseTmp = impGetSpillTmpBase(block);
        }

        // Spill all stack entries into temps

        JITDUMP("\nSpilling stack entries into temps\n");
        for (unsigned level = 0, tempNum = baseTmp; level < stackState.esStackDepth; level++, tempNum++)
        {
            StackEntry& entry = stackState.esStack[level];
            const SoaRefOperand* source = entry.seTypeInfo.GetSoaRefOperand();
            SoaRefOperand* target = nullptr;
            if (!soaSpills.Lookup(tempNum, &target) && (source != nullptr))
            {
                unsigned array = lvaGrabTemp(true DEBUGARG("SoA stack clique array"));
                unsigned index = lvaGrabTemp(true DEBUGARG("SoA stack clique index"));
                target = new (this, CMK_ImpStack) SoaRefOperand{source->elementClass, array, index, tempNum};
                soaSpills.Set(tempNum, target);
                // A predecessor imported as an ordinary byref must also clear the array
                // on its edge. Reimport the clique as for a change of spill-slot type.
                reimportSpillClique = true;
            }
            if (target != nullptr)
            {
                if ((source != nullptr) && (source->elementClass != target->elementClass))
                    BADCODE("Conflicting SoA types in evaluation stack slot");
                if ((source == nullptr) && !entry.val->TypeIs(TYP_BYREF))
                    BADCODE("A SoA reference can only merge with a managed byref");
                impStoreToTemp(target->array, source == nullptr ? static_cast<GenTree*>(gtNewNull())
                                                               : gtNewLclvNode(source->array, TYP_REF), level);
                impStoreToTemp(target->index, source == nullptr ? gtNewZeroConNode(TYP_I_IMPL)
                                                               : gtNewLclvNode(source->index, TYP_I_IMPL), level);
                if (source != nullptr)
                {
                    entry.val = source->raw == BAD_VAR_NUM ? gtNewZeroConNode(TYP_BYREF)
                                                          : gtNewLclvNode(source->raw, TYP_BYREF);
                    entry.seTypeInfo = typeInfo(TYP_BYREF);
                }
            }
            GenTree* tree = entry.val;

            // VC generates code where it pushes a byref from one branch, and an int (ldc.i4 0) from
            // the other. This should merge to a byref in unverifiable code.
            // However, if the branch which leaves the TYP_I_IMPL on the stack is imported first, the
            // successor would be imported assuming there was a TYP_I_IMPL on
            // the stack. Thus the value would not get GC-tracked. Hence,
            // change the temp to TYP_BYREF and reimport the clique.
            LclVarDsc* tempDsc = lvaGetDesc(tempNum);
            if (tree->TypeIs(TYP_BYREF) && tempDsc->TypeIs(TYP_I_IMPL))
            {
                tempDsc->lvType     = TYP_BYREF;
                reimportSpillClique = true;
            }

#ifdef TARGET_64BIT
            if ((genActualType(tree) == TYP_I_IMPL) && tempDsc->TypeIs(TYP_INT))
            {
                // Some other block in the spill clique set this to "int", but now we have "native int".
                // Change the type and go back to re-import any blocks that used the wrong type.
                tempDsc->lvType     = TYP_I_IMPL;
                reimportSpillClique = true;
            }
            else if ((genActualType(tree) == TYP_INT) && tempDsc->TypeIs(TYP_I_IMPL))
            {
                // Spill clique has decided this should be "native int", but this block only pushes an "int".
                // Insert a sign-extension to "native int" so we match the clique.
                stackState.esStack[level].val = gtNewCastNode(TYP_I_IMPL, tree, false, TYP_I_IMPL);
            }

            // Consider the case where one branch left a 'byref' on the stack and the other leaves
            // an 'int'. On 32-bit, this is allowed (in non-verifiable code) since they are the same
            // size. JIT64 managed to make this work on 64-bit. For compatibility, we support JIT64
            // behavior instead of asserting and then generating bad code (where we save/restore the
            // low 32 bits of a byref pointer to an 'int' sized local). If the 'int' side has been
            // imported already, we need to change the type of the local and reimport the spill clique.
            // If the 'byref' side has imported, we insert a cast from int to 'native int' to match
            // the 'byref' size.
            if ((genActualType(tree) == TYP_BYREF) && tempDsc->TypeIs(TYP_INT))
            {
                // Some other block in the spill clique set this to "int", but now we have "byref".
                // Change the type and go back to re-import any blocks that used the wrong type.
                tempDsc->lvType     = TYP_BYREF;
                reimportSpillClique = true;
            }
            else if ((genActualType(tree) == TYP_INT) && tempDsc->TypeIs(TYP_BYREF))
            {
                // Spill clique has decided this should be "byref", but this block only pushes an "int".
                // Insert a sign-extension to "native int" so we match the clique size.
                stackState.esStack[level].val = gtNewCastNode(TYP_I_IMPL, tree, false, TYP_I_IMPL);
            }

#endif // TARGET_64BIT

            if (tree->TypeIs(TYP_DOUBLE) && (tempDsc->lvType == TYP_FLOAT))
            {
                // Some other block in the spill clique set this to "float", but now we have "double".
                // Change the type and go back to re-import any blocks that used the wrong type.
                tempDsc->lvType     = TYP_DOUBLE;
                reimportSpillClique = true;
            }
            else if (tree->TypeIs(TYP_FLOAT) && tempDsc->TypeIs(TYP_DOUBLE))
            {
                // Spill clique has decided this should be "double", but this block only pushes a "float".
                // Insert a cast to "double" so we match the clique.
                stackState.esStack[level].val = gtNewCastNode(TYP_DOUBLE, tree, false, TYP_DOUBLE);
            }

            /* If addStmt has a reference to tempNum (can only happen if we
               are spilling to the temps already used by a previous block),
               we need to spill addStmt */

            if ((addStmt != nullptr) && !newTemps && gtHasRef(addStmt->GetRootNode(), tempNum))
            {
                GenTree* addTree = addStmt->GetRootNode();

                if (addTree->OperIs(GT_JTRUE))
                {
                    GenTree* relOp = addTree->AsOp()->gtOp1;
                    assert(relOp->OperIsCompare());

                    var_types type = genActualType(relOp->AsOp()->gtOp1->TypeGet());

                    if (gtHasRef(relOp->AsOp()->gtOp1, tempNum))
                    {
                        unsigned temp = lvaGrabTemp(true DEBUGARG("spill addStmt JTRUE ref Op1"));
                        impStoreToTemp(temp, relOp->AsOp()->gtOp1, level);
                        type                 = genActualType(lvaTable[temp].TypeGet());
                        relOp->AsOp()->gtOp1 = gtNewLclvNode(temp, type);
                    }

                    if (gtHasRef(relOp->AsOp()->gtOp2, tempNum))
                    {
                        unsigned temp = lvaGrabTemp(true DEBUGARG("spill addStmt JTRUE ref Op2"));
                        impStoreToTemp(temp, relOp->AsOp()->gtOp2, level);
                        type                 = genActualType(lvaTable[temp].TypeGet());
                        relOp->AsOp()->gtOp2 = gtNewLclvNode(temp, type);
                    }
                }
                else
                {
                    assert(addTree->OperIs(GT_SWITCH) && genActualTypeIsIntOrI(addTree->AsOp()->gtOp1->TypeGet()));

                    unsigned temp = lvaGrabTemp(true DEBUGARG("spill addStmt SWITCH"));
                    impStoreToTemp(temp, addTree->AsOp()->gtOp1, level);
                    addTree->AsOp()->gtOp1 = gtNewLclvNode(temp, genActualType(addTree->AsOp()->gtOp1->TypeGet()));
                }
            }

            /* Spill the stack entry, and replace with the temp */

            if (!impSpillStackEntry(level, tempNum
#ifdef DEBUG
                                    ,
                                    true, "Spill Stack Entry"
#endif
                                    ))
            {
                if (markImport)
                {
                    BADCODE("bad stack state");
                }

                goto SPILLSTACK;
            }
        }

        /* Put back the 'jtrue'/'switch' if we removed it earlier */

        if (addStmt != nullptr)
        {
            impAppendStmt(addStmt, CHECK_SPILL_NONE);
        }
    }

    // Some of the append/spill logic works on compCurBB

    assert(compCurBB == block);

    /* Save the tree list in the block */
    impEndTreeList(block);

    // impEndTreeList sets BBF_IMPORTED on the block
    // We do *NOT* want to set it later than this because
    // impReimportSpillClique might clear it if this block is both a
    // predecessor and successor in the current spill clique
    assert(block->HasFlag(BBF_IMPORTED));

    // If we had a int/native int, or float/double collision, we need to re-import
    if (reimportSpillClique)
    {
        // This will re-import all the successors of block (as well as each of their predecessors)
        impReimportSpillClique(block);

        // We don't expect to see BBJ_EHFILTERRET here.
        assert(!block->KindIs(BBJ_EHFILTERRET));

        for (BasicBlock* const succ : block->Succs())
        {
            if (!succ->HasFlag(BBF_IMPORTED))
            {
                impImportBlockPending(succ);
            }
        }
    }
    else // the normal case
    {
        // otherwise just import the successors of block

        // Does this block jump to any other blocks?
        // Filter successor from BBJ_EHFILTERRET have already been handled above in the call
        // to impVerifyEHBlock().
        if (!block->KindIs(BBJ_EHFILTERRET))
        {
            for (BasicBlock* const succ : block->Succs())
            {
                impImportBlockPending(succ);
            }
        }
    }
}

//------------------------------------------------------------------------
// impImportBlockPending: ensure that block will be imported
//
// Arguments:
//    block - block that should be imported.
//
// Notes:
//   Ensures that "block" is a member of the list of BBs waiting to be imported, pushing it on the list if
//   necessary (and ensures that it is a member of the set of BB's on the list, by setting its byte in
//   impPendingBlockMembers).  Does *NOT* change the existing "pre-state" of the block.
//
//   Merges the current verification state into the verification state of "block" (its "pre-state")./
//
void Compiler::impImportBlockPending(BasicBlock* block)
{
    JITDUMP("\nimpImportBlockPending for " FMT_BB "\n", block->bbNum);

    // We will add a block to the pending set if it has not already been imported (or needs to be re-imported),
    // or if it has, but merging in a predecessor's post-state changes the block's pre-state.
    // (When we're doing verification, we always attempt the merge to detect verification errors.)

    // If the block has not been imported, add to pending set.
    bool addToPending = !block->HasFlag(BBF_IMPORTED);

    // Initialize bbEntryState the first time we try to add this block to the pending list.
    // A nullptr bbEntryState means that the block does not yet have a recorded pre-state,
    // which corresponds to having no established (i.e. empty) stack depth on entry.
    if ((block->GetEntryState() == nullptr) && !block->HasFlag(BBF_IMPORTED) && (impGetPendingBlockMember(block) == 0))
    {
        initBBEntryState(block, &stackState);
        assert(addToPending);
        assert(impGetPendingBlockMember(block) == 0);
    }
    else
    {
        // The stack should have the same height on entry to the block from all its predecessors.
        if (block->bbStackDepthOnEntry() != stackState.esStackDepth)
        {
#ifdef DEBUG
            char buffer[400];
            sprintf_s(buffer, sizeof(buffer),
                      "Block at offset %4.4x to %4.4x in %0.200s entered with different stack depths.\n"
                      "Previous depth was %d, current depth is %d",
                      block->bbCodeOffs, block->bbCodeOffsEnd, info.compFullName, block->bbStackDepthOnEntry(),
                      stackState.esStackDepth);
            buffer[400 - 1] = 0;
            NO_WAY(buffer);
#else
            NO_WAY("Block entered with different stack depths");
#endif
        }

        if (!addToPending)
        {
            return;
        }

        if (block->bbStackDepthOnEntry() > 0)
        {
            // We need to fix the types of any spill temps that might have changed:
            //   int->native int, float->double, int->byref, etc.
            impRetypeEntryStateTemps(block);
        }

        // OK, we must add to the pending list, if it's not already in it.
        if (impGetPendingBlockMember(block) != 0)
        {
            return;
        }
    }

    // Get an entry to add to the pending list

    PendingDsc* dsc;

    if (impPendingFree)
    {
        // We can reuse one of the freed up dscs.
        dsc            = impPendingFree;
        impPendingFree = dsc->pdNext;
    }
    else
    {
        // We have to create a new dsc
        dsc = new (this, CMK_ImpStack) PendingDsc;
    }

    dsc->pdBB                 = block;
    dsc->pdSavedStack.ssDepth = stackState.esStackDepth;

    // Save the stack trees for later

    if (stackState.esStackDepth)
    {
        impSaveStackState(&dsc->pdSavedStack, false);
    }

    // Add the entry to the pending list

    dsc->pdNext    = impPendingList;
    impPendingList = dsc;
    impSetPendingBlockMember(block, 1); // And indicate that it's now a member of the set.

    // Various assertions require us to now to consider the block as not imported (at least for
    // the final time...)
    block->RemoveFlags(BBF_IMPORTED);

#ifdef DEBUG
    if (verbose && 0)
    {
        printf("Added PendingDsc - %p for " FMT_BB "\n", dspPtr(dsc), block->bbNum);
    }
#endif
}

/*****************************************************************************/
//
// Ensures that "block" is a member of the list of BBs waiting to be imported, pushing it on the list if
// necessary (and ensures that it is a member of the set of BB's on the list, by setting its byte in
// impPendingBlockMembers).  Does *NOT* change the existing "pre-state" of the block.

void Compiler::impReimportBlockPending(BasicBlock* block)
{
    JITDUMP("\nimpReimportBlockPending for " FMT_BB, block->bbNum);

    assert(block->HasFlag(BBF_IMPORTED));

    // OK, we must add to the pending list, if it's not already in it.
    if (impGetPendingBlockMember(block) != 0)
    {
        return;
    }

    // Get an entry to add to the pending list

    PendingDsc* dsc;

    if (impPendingFree)
    {
        // We can reuse one of the freed up dscs.
        dsc            = impPendingFree;
        impPendingFree = dsc->pdNext;
    }
    else
    {
        // We have to create a new dsc
        dsc = new (this, CMK_ImpStack) PendingDsc;
    }

    dsc->pdBB = block;

    if (block->GetEntryState())
    {
        dsc->pdSavedStack.ssDepth = block->GetEntryState()->esStackDepth;
        dsc->pdSavedStack.ssTrees = block->GetEntryState()->esStack;
    }
    else
    {
        dsc->pdSavedStack.ssDepth = 0;
        dsc->pdSavedStack.ssTrees = nullptr;
    }

    // Add the entry to the pending list

    dsc->pdNext    = impPendingList;
    impPendingList = dsc;
    impSetPendingBlockMember(block, 1); // And indicate that it's now a member of the set.

    // Various assertions require us to now to consider the block as not imported (at least for
    // the final time...)
    block->RemoveFlags(BBF_IMPORTED);

#ifdef DEBUG
    if (verbose && 0)
    {
        printf("Added PendingDsc - %p for " FMT_BB "\n", dspPtr(dsc), block->bbNum);
    }
#endif
}

void* Compiler::BlockListNode::operator new(size_t sz, Compiler* comp)
{
    if (comp->impBlockListNodeFreeList == nullptr)
    {
        return comp->getAllocator(CMK_BasicBlock).allocate<BlockListNode>(1);
    }
    else
    {
        BlockListNode* res             = comp->impBlockListNodeFreeList;
        comp->impBlockListNodeFreeList = res->m_next;
        return res;
    }
}

void Compiler::FreeBlockListNode(Compiler::BlockListNode* node)
{
    node->m_next             = impBlockListNodeFreeList;
    impBlockListNodeFreeList = node;
}

void Compiler::impWalkSpillCliqueFromPred(BasicBlock* block, SpillCliqueWalker* callback)
{
    bool toDo = true;

    BlockListNode* succCliqueToDo = nullptr;
    BlockListNode* predCliqueToDo = new (this) BlockListNode(block);
    while (toDo)
    {
        toDo = false;
        // Look at the successors of every member of the predecessor to-do list.
        while (predCliqueToDo != nullptr)
        {
            BlockListNode* node = predCliqueToDo;
            predCliqueToDo      = node->m_next;
            BasicBlock* blk     = node->m_blk;
            FreeBlockListNode(node);

            for (BasicBlock* const succ : blk->Succs())
            {
                // If it's not already in the clique, add it, and also add it
                // as a member of the successor "toDo" set.
                if (impSpillCliqueGetMember(SpillCliqueSucc, succ) == 0)
                {
                    callback->Visit(SpillCliqueSucc, succ);
                    impSpillCliqueSetMember(SpillCliqueSucc, succ, 1);
                    succCliqueToDo = new (this) BlockListNode(succ, succCliqueToDo);
                    toDo           = true;
                }
            }
        }
        // Look at the predecessors of every member of the successor to-do list.
        while (succCliqueToDo != nullptr)
        {
            BlockListNode* node = succCliqueToDo;
            succCliqueToDo      = node->m_next;
            BasicBlock* blk     = node->m_blk;
            FreeBlockListNode(node);

            for (BasicBlock* predBlock : blk->PredBlocks())
            {
                // If it's not already in the clique, add it, and also add it
                // as a member of the predecessor "toDo" set.
                if (impSpillCliqueGetMember(SpillCliquePred, predBlock) == 0)
                {
                    callback->Visit(SpillCliquePred, predBlock);
                    impSpillCliqueSetMember(SpillCliquePred, predBlock, 1);
                    predCliqueToDo = new (this) BlockListNode(predBlock, predCliqueToDo);
                    toDo           = true;
                }
            }
        }
    }

    // If this fails, it means we didn't walk the spill clique properly and somehow managed
    // miss walking back to include the predecessor we started from.
    // This most likely cause: missing or out of date bbPreds
    assert(impSpillCliqueGetMember(SpillCliquePred, block) != 0);
}

void Compiler::SetSpillTempsBase::Visit(SpillCliqueDir predOrSucc, BasicBlock* blk)
{
    if (predOrSucc == SpillCliqueSucc)
    {
        assert(blk->bbStkTempsIn == NO_BASE_TMP); // Should not already be a member of a clique as a successor.
        blk->bbStkTempsIn = m_baseTmp;
    }
    else
    {
        assert(predOrSucc == SpillCliquePred);
        assert(blk->bbStkTempsOut == NO_BASE_TMP); // Should not already be a member of a clique as a predecessor.
        blk->bbStkTempsOut = m_baseTmp;
    }
}

void Compiler::ReimportSpillClique::Visit(SpillCliqueDir predOrSucc, BasicBlock* blk)
{
    // For Preds we could be a little smarter and just find the existing store
    // and re-type it/add a cast, but that is complicated and hopefully very rare, so
    // just re-import the whole block (just like we do for successors)

    if (!blk->HasFlag(BBF_IMPORTED) && (m_compiler->impGetPendingBlockMember(blk) == 0))
    {
        // If we haven't imported this block (EntryState == NULL) and we're not going to
        // (because it isn't on the pending list) then just ignore it for now.
        assert(blk->GetEntryState() == nullptr);
        return;
    }

    // For successors we have a valid stackState, so just mark them for reimport
    // the 'normal' way
    // Unlike predecessors, we *DO* need to reimport the current block because the
    // initial import had the wrong entry state types.
    // Similarly, blocks that are currently on the pending list, still need to call
    // impImportBlockPending to fixup their entry state.
    if (predOrSucc == SpillCliqueSucc)
    {
        m_compiler->impReimportMarkBlock(blk);

        // Set the current stack state to that of the blk->bbEntryState
        m_compiler->resetCurrentState(blk, &m_compiler->stackState);

        m_compiler->impImportBlockPending(blk);
    }
    else if ((blk != m_compiler->compCurBB) && blk->HasFlag(BBF_IMPORTED))
    {
        // As described above, we are only visiting predecessors so they can
        // add the appropriate casts, since we have already done that for the current
        // block, it does not need to be reimported.
        // Nor do we need to reimport blocks that are still pending, but not yet
        // imported.
        //
        // For predecessors, we have no state to seed the EntryState, so we just have
        // to assume the existing one is correct.
        // If the block is also a successor, it will get the EntryState properly
        // updated when it is visited as a successor in the above "if" block.
        assert(predOrSucc == SpillCliquePred);
        m_compiler->impReimportBlockPending(blk);
    }
}

// Re-type the incoming lclVar nodes to match the varDsc.
void Compiler::impRetypeEntryStateTemps(BasicBlock* blk)
{
    if (blk->GetEntryState() != nullptr)
    {
        EntryState* es = blk->GetEntryState();
        for (unsigned level = 0; level < es->esStackDepth; level++)
        {
            GenTree* tree = es->esStack[level].val;
            if (tree->OperIs(GT_LCL_VAR) || tree->OperIs(GT_LCL_FLD))
            {
                es->esStack[level].val->gtType = lvaGetDesc(tree->AsLclVarCommon())->TypeGet();
            }
        }
    }
}

unsigned Compiler::impGetSpillTmpBase(BasicBlock* block)
{
    if (block->bbStkTempsOut != NO_BASE_TMP)
    {
        return block->bbStkTempsOut;
    }

#ifdef DEBUG
    if (verbose)
    {
        printf("\n*************** In impGetSpillTmpBase(" FMT_BB ")\n", block->bbNum);
    }
#endif // DEBUG

    // Otherwise, choose one, and propagate to all members of the spill clique.
    // Grab enough temps for the whole stack.
    unsigned          baseTmp = lvaGrabTemps(stackState.esStackDepth DEBUGARG("IL Stack Entries"));
    SetSpillTempsBase callback(baseTmp);

    // We do *NOT* need to reset the SpillClique*Members because a block can only be the predecessor
    // to one spill clique, and similarly can only be the successor to one spill clique
    impWalkSpillCliqueFromPred(block, &callback);

    return baseTmp;
}

void Compiler::impReimportSpillClique(BasicBlock* block)
{
#ifdef DEBUG
    if (verbose)
    {
        printf("\n*************** In impReimportSpillClique(" FMT_BB ")\n", block->bbNum);
    }
#endif // DEBUG

    // If we get here, it is because this block is already part of a spill clique
    // and one predecessor had an outgoing live stack slot of type int, and this
    // block has an outgoing live stack slot of type native int.
    // We need to reset these before traversal because they have already been set
    // by the previous walk to determine all the members of the spill clique.
    impInlineRoot()->impSpillCliquePredMembers.Reset();
    impInlineRoot()->impSpillCliqueSuccMembers.Reset();

    ReimportSpillClique callback(this);

    impWalkSpillCliqueFromPred(block, &callback);
}

// Set the pre-state of "block" (which should not have a pre-state allocated) to
// a copy of "srcState", cloning tree pointers as required.
void Compiler::initBBEntryState(BasicBlock* block, EntryState* srcState)
{
    if (srcState->esStackDepth == 0)
    {
        block->SetEntryState(nullptr);
        return;
    }

    block->SetEntryState(getAllocator(CMK_ImpStack).allocate<EntryState>(1));

    block->GetEntryState()->esStackDepth = srcState->esStackDepth;

    if (srcState->esStackDepth > 0)
    {
        block->bbSetStack(new (this, CMK_ImpStack) StackEntry[srcState->esStackDepth]);
        unsigned stackSize = srcState->esStackDepth * sizeof(StackEntry);

        memcpy(block->GetEntryState()->esStack, srcState->esStack, stackSize);
        for (unsigned level = 0; level < srcState->esStackDepth; level++)
        {
            GenTree* tree                              = srcState->esStack[level].val;
            block->GetEntryState()->esStack[level].val = gtCloneExpr(tree);
        }
    }
}

/*
 * Resets the current state to the state at the start of the basic block
 */
void Compiler::resetCurrentState(BasicBlock* block, EntryState* destState)
{
    if (block->GetEntryState() == nullptr)
    {
        destState->esStackDepth = 0;
        return;
    }

    destState->esStackDepth = block->GetEntryState()->esStackDepth;

    if (destState->esStackDepth > 0)
    {
        unsigned stackSize = destState->esStackDepth * sizeof(StackEntry);

        memcpy(destState->esStack, block->bbStackOnEntry(), stackSize);
    }
}

void Compiler::initCurrentState()
{
    // initialize stack info
    stackState.esStackDepth = 0;
    assert(stackState.esStack != nullptr);

    // copy current state to entry state of first BB
    initBBEntryState(fgFirstBB, &stackState);
}

Compiler* Compiler::impInlineRoot()
{
    if (impInlineInfo == nullptr)
    {
        return this;
    }
    else
    {
        return impInlineInfo->InlineRoot;
    }
}

BYTE Compiler::impSpillCliqueGetMember(SpillCliqueDir predOrSucc, BasicBlock* blk)
{
    if (predOrSucc == SpillCliquePred)
    {
        return impInlineRoot()->impSpillCliquePredMembers.Get(blk->bbInd());
    }
    else
    {
        assert(predOrSucc == SpillCliqueSucc);
        return impInlineRoot()->impSpillCliqueSuccMembers.Get(blk->bbInd());
    }
}

void Compiler::impSpillCliqueSetMember(SpillCliqueDir predOrSucc, BasicBlock* blk, BYTE val)
{
    if (predOrSucc == SpillCliquePred)
    {
        impInlineRoot()->impSpillCliquePredMembers.Set(blk->bbInd(), val);
    }
    else
    {
        assert(predOrSucc == SpillCliqueSucc);
        impInlineRoot()->impSpillCliqueSuccMembers.Set(blk->bbInd(), val);
    }
}

//------------------------------------------------------------------------
// impImport: convert IL into jit IR
//
// Notes:
//
// The basic flowgraph has already been constructed. Blocks are filled in
// by the importer as they are discovered to be reachable.
//
// Blocks may be added to provide the right structure for various EH
// constructs (notably LEAVEs from catches and finallies).
//
void Compiler::impImport()
{
    Compiler* const inlineRoot = impInlineRoot();

    if (info.compMaxStack <= SMALL_STACK_SIZE)
    {
        impStkSize = SMALL_STACK_SIZE;
    }
    else
    {
        impStkSize = info.compMaxStack;
    }

    if (this == inlineRoot)
    {
        // Allocate the stack contents
        stackState.esStack = new (this, CMK_ImpStack) StackEntry[impStkSize];
    }
    else
    {
        // This is the inlinee compiler, steal the stack from the inliner compiler
        // (after ensuring that it is large enough).
        if (inlineRoot->impStkSize < impStkSize)
        {
            inlineRoot->impStkSize         = impStkSize;
            inlineRoot->stackState.esStack = new (this, CMK_ImpStack) StackEntry[impStkSize];
        }

        stackState.esStack = inlineRoot->stackState.esStack;
    }

    // initialize the entry state at start of method
    initCurrentState();

    // Initialize stuff related to figuring "spill cliques" (see spec comment for impGetSpillTmpBase).
    if (this == inlineRoot) // These are only used on the root of the inlining tree.
    {
        // We have initialized these previously, but to size 0.  Make them larger.
        impPendingBlockMembers.Init(getAllocator(), fgBBNumMax * 2);
        impSpillCliquePredMembers.Init(getAllocator(), fgBBNumMax * 2);
        impSpillCliqueSuccMembers.Init(getAllocator(), fgBBNumMax * 2);
    }
    inlineRoot->impPendingBlockMembers.Reset(fgBBNumMax * 2);
    inlineRoot->impSpillCliquePredMembers.Reset(fgBBNumMax * 2);
    inlineRoot->impSpillCliqueSuccMembers.Reset(fgBBNumMax * 2);
    impBlockListNodeFreeList = nullptr;

#ifdef DEBUG
    impLastILoffsStmt   = nullptr;
    impNestedStackSpill = false;
#endif
    impBoxTemp = BAD_VAR_NUM;

    impPendingList = impPendingFree = nullptr;

    // Skip leading internal blocks.
    // These can arise from needing a leading scratch BB, from EH normalization, and from OSR entry redirects.
    //
    BasicBlock* entryBlock = fgFirstBB;

    while (entryBlock->HasFlag(BBF_INTERNAL))
    {
        JITDUMP("Marking leading BBF_INTERNAL block " FMT_BB " as BBF_IMPORTED\n", entryBlock->bbNum);
        entryBlock->SetFlags(BBF_IMPORTED);

        assert(entryBlock->KindIs(BBJ_ALWAYS));
        entryBlock = entryBlock->GetTarget();
    }

    // Note for OSR we'd like to be able to verify this block must be
    // stack empty, but won't know that until we've imported...so instead
    // we'll BADCODE out if we mess up.
    //
    // (the concern here is that the runtime asks us to OSR a
    // different IL version than the one that matched the method that
    // triggered OSR).  This should not happen but I might have the
    // IL versioning stuff wrong.
    //
    // TODO: we also currently expect this block to be a join point,
    // which we should verify over when we find jump targets.
    impImportBlockPending(entryBlock);

    if (opts.IsOSR())
    {
        // We now import all the IR and keep it around so we can
        // analyze address exposure more robustly.
        //
        JITDUMP("OSR: protecting original method entry " FMT_BB "\n", fgEntryBB->bbNum);
        impImportBlockPending(fgEntryBB);
        fgEntryBB->bbRefs++;
        fgEntryBBExtraRefs++;
    }

    bool hasSoaLdelema = false;
    SoaRefLocal* soaRefs = impFindSoaRefLocals(&hasSoaLdelema);
    SoaSpillMap soaSpills(getAllocator(CMK_ImpStack));

    /* Import blocks in the worker-list until there are no more */

    while (impPendingList)
    {
        /* Remove the entry at the front of the list */

        PendingDsc* dsc = impPendingList;
        impPendingList  = impPendingList->pdNext;
        impSetPendingBlockMember(dsc->pdBB, 0);

        /* Restore the stack state */

        stackState.esStackDepth = dsc->pdSavedStack.ssDepth;
        if (stackState.esStackDepth)
        {
            impRestoreStackState(&dsc->pdSavedStack);
        }

        /* Add the entry to the free list for reuse */

        dsc->pdNext    = impPendingFree;
        impPendingFree = dsc;

        /* Now import the block */
        impImportBlock(dsc->pdBB, soaRefs, soaSpills, hasSoaLdelema);

        if (compDonotInline())
        {
            return;
        }
    }

    // If the method had EH, we may be missing some pred edges
    // (notably those from BBJ_EHFINALLYRET blocks). Add them.
    //
    if (info.compXcptnsCount > 0)
    {
        impFixPredLists();
        JITDUMP("\nAfter impImport() added blocks for try,catch,finally");
        JITDUMPEXEC(fgDispBasicBlocks());
    }
}

//------------------------------------------------------------------------
// impFixPredLists: add pred edges from finally returns to their continuations
//
// Notes:
//   These edges were not added during the initial pred list computation,
//   because the initial flow graph does not contain the callfinally
//   block pairs; those blocks are added during importation.
//
//   We rely on handler blocks being lexically contiguous between begin and last.
//
void Compiler::impFixPredLists()
{
    unsigned   XTnum               = 0;
    bool       added               = false;
    const bool usingProfileWeights = fgIsUsingProfileWeights();

    for (EHblkDsc* HBtab = compHndBBtab; XTnum < compHndBBtabCount; XTnum++, HBtab++)
    {
        if (HBtab->HasFinallyHandler())
        {
            BasicBlock* const finallyBegBlock  = HBtab->ebdHndBeg;
            BasicBlock* const finallyLastBlock = HBtab->ebdHndLast;
            unsigned          predCount        = (unsigned)-1;
            const weight_t    finallyWeight    = finallyBegBlock->bbWeight;

            for (BasicBlock* const finallyBlock : BasicBlockRangeList(finallyBegBlock, finallyLastBlock))
            {
                if (finallyBlock->getHndIndex() != XTnum)
                {
                    // Must be a nested handler... we could skip to its last
                    //
                    continue;
                }

                if (!finallyBlock->KindIs(BBJ_EHFINALLYRET))
                {
                    continue;
                }

                // Count the number of predecessors. Then we can allocate the bbEhfTargets table and fill it in.
                // We only need to count once, since it's invariant with the finally block.
                if (predCount == (unsigned)-1)
                {
                    predCount = 0;
                    for (BasicBlock* const predBlock : finallyBegBlock->PredBlocks())
                    {
                        // We only care about preds that are callfinallies.
                        //
                        if (!predBlock->KindIs(BBJ_CALLFINALLY))
                        {
                            continue;
                        }
                        ++predCount;
                    }
                }

                BBJumpTable* jumpEhf;

                if (predCount > 0)
                {
                    FlowEdge** const succTab             = new (this, CMK_FlowEdge) FlowEdge*[predCount];
                    unsigned         predNum             = 0;
                    weight_t         remainingLikelihood = 1.0;
                    for (BasicBlock* const predBlock : finallyBegBlock->PredBlocks())
                    {
                        // We only care about preds that are callfinallies.
                        //
                        if (!predBlock->KindIs(BBJ_CALLFINALLY))
                        {
                            continue;
                        }

                        BasicBlock* const continuation = predBlock->Next();
                        FlowEdge* const   newEdge      = fgAddRefPred(continuation, finallyBlock);

                        if (usingProfileWeights && (finallyWeight != BB_ZERO_WEIGHT))
                        {
                            // Derive edge likelihood from the entry block's weight relative to other entries.
                            //
                            const weight_t callFinallyWeight = predBlock->bbWeight;
                            const weight_t likelihood        = min(callFinallyWeight / finallyWeight, 1.0);
                            newEdge->setLikelihood(min(likelihood, remainingLikelihood));
                            remainingLikelihood = max(BB_ZERO_WEIGHT, remainingLikelihood - likelihood);
                        }
                        else
                        {
                            // If we don't have profile data, evenly distribute the likelihoods.
                            //
                            newEdge->setLikelihood(1.0 / predCount);
                        }

                        succTab[predNum++] = newEdge;

                        if (!added)
                        {
                            JITDUMP("\nAdding pred edges from BBJ_EHFINALLYRET blocks\n");
                            added = true;
                        }
                    }

                    assert(predNum == predCount);
                    jumpEhf = new (this, CMK_FlowEdge) BBJumpTable(succTab, predCount);
                }
                else
                {
                    // It's possible for the `finally` to have no CALLFINALLY predecessors if the `try` block
                    // has an unconditional `throw` (the finally will still be invoked in the exceptional
                    // case via the runtime). In that case, jumpEhf->succCount remains the default, zero,
                    // and jumpEhf->succs remains the default, nullptr.
                    jumpEhf = new (this, CMK_FlowEdge) BBJumpTable();
                }

                finallyBlock->SetEhfTargets(jumpEhf);
            }

            if (usingProfileWeights)
            {
                // Compute new flow into the finally region's continuation successors.
                //
                bool profileConsistent = true;
                for (BasicBlock* const callFinally : finallyBegBlock->PredBlocks())
                {
                    if (!callFinally->KindIs(BBJ_CALLFINALLY))
                    {
                        continue;
                    }

                    BasicBlock* const callFinallyRet = callFinally->Next();
                    callFinallyRet->setBBProfileWeight(callFinallyRet->computeIncomingWeight());
                    profileConsistent &=
                        fgProfileWeightsConsistentOrSmall(callFinally->bbWeight, callFinallyRet->bbWeight);
                }

                if (!profileConsistent)
                {
                    JITDUMP("Flow into finally handler EH%u does not match outgoing flow. Data %s inconsistent.\n",
                            XTnum, fgPgoConsistent ? "is now" : "was already");
                    fgPgoConsistent = false;
                }
            }
        }
    }
}

//------------------------------------------------------------------------
// impIsInvariant: check if a tree (created during import) is invariant.
//
// Arguments:
//   tree -- The tree
//
// Returns:
//   true if it is invariant
//
// Remarks:
//   This is a variant of GenTree::IsInvariant that is more suitable for use
//   during import. Unlike that function, this one handles GT_FIELD_ADDR nodes.
//
bool Compiler::impIsInvariant(const GenTree* tree)
{
    return tree->OperIsConst() || impIsAddressInLocal(tree) || tree->OperIs(GT_FTN_ADDR);
}

//------------------------------------------------------------------------
// impIsAddressInLocal:
//   Check to see if the tree is the address of a local or
//   the address of a field in a local.
// Arguments:
//     tree -- The tree
//     lclVarTreeOut -- [out] the local that this points into
//
// Returns:
//     true if it points into a local
//
bool Compiler::impIsAddressInLocal(const GenTree* tree, GenTree** lclVarTreeOut)
{
    const GenTree* op = gtPeelFieldAddrs(tree);

    if (op->OperIs(GT_LCL_ADDR))
    {
        if (lclVarTreeOut != nullptr)
        {
            *lclVarTreeOut = const_cast<GenTree*>(op);
        }

        return true;
    }

    return false;
}

//------------------------------------------------------------------------
// impMakeDiscretionaryInlineObservations: make observations that help
// determine the profitability of a discretionary inline
//
// Arguments:
//    pInlineInfo -- InlineInfo for the inline, or null for the prejit root
//    inlineResult -- InlineResult accumulating information about this inline
//
// Notes:
//    If inlining or prejitting the root, this method also makes
//    various observations about the method that factor into inline
//    decisions. It sets `compNativeSizeEstimate` as a side effect.

void Compiler::impMakeDiscretionaryInlineObservations(InlineInfo* pInlineInfo, InlineResult* inlineResult)
{
    assert((pInlineInfo != nullptr && compIsForInlining()) || // Perform the actual inlining.
           (pInlineInfo == nullptr && !compIsForInlining())   // Calculate the static inlining hint for AOT.
    );

    // If we're really inlining, we should just have one result in play.
    assert((pInlineInfo == nullptr) || (inlineResult == pInlineInfo->inlineResult));

    // If this is a "forceinline" method, the JIT probably shouldn't have gone
    // to the trouble of estimating the native code size. Even if it did, it
    // shouldn't be relying on the result of this method.
    assert(inlineResult->GetObservation() == InlineObservation::CALLEE_IS_DISCRETIONARY_INLINE);

    // Note if the caller contains NEWOBJ or NEWARR.
    Compiler* rootCompiler = impInlineRoot();

    if ((rootCompiler->optMethodFlags & OMF_HAS_NEWARRAY) != 0)
    {
        inlineResult->Note(InlineObservation::CALLER_HAS_NEWARRAY);
    }

    if ((rootCompiler->optMethodFlags & OMF_HAS_NEWOBJ) != 0)
    {
        inlineResult->Note(InlineObservation::CALLER_HAS_NEWOBJ);
    }

    bool calleeIsStatic  = (info.compFlags & CORINFO_FLG_STATIC) != 0;
    bool isSpecialMethod = (info.compFlags & CORINFO_FLG_CONSTRUCTOR) != 0;

    if (isSpecialMethod)
    {
        if (calleeIsStatic)
        {
            inlineResult->Note(InlineObservation::CALLEE_IS_CLASS_CTOR);
        }
        else
        {
            inlineResult->Note(InlineObservation::CALLEE_IS_INSTANCE_CTOR);
        }
    }
    else if (!calleeIsStatic)
    {
        // Callee is an instance method.
        //
        // Check if the callee has the same 'this' as the root.
        if (pInlineInfo != nullptr)
        {
            GenTree* thisArg = pInlineInfo->iciCall->AsCall()->gtArgs.GetThisArg()->GetNode();
            assert(thisArg);
            bool isSameThis = impIsThis(thisArg);
            inlineResult->NoteBool(InlineObservation::CALLSITE_IS_SAME_THIS, isSameThis);
        }
    }

    bool callsiteIsGeneric = (rootCompiler->info.compMethodInfo->args.sigInst.methInstCount != 0) ||
                             (rootCompiler->info.compMethodInfo->args.sigInst.classInstCount != 0);

    bool calleeIsGeneric = (info.compMethodInfo->args.sigInst.methInstCount != 0) ||
                           (info.compMethodInfo->args.sigInst.classInstCount != 0);

    if (!callsiteIsGeneric && calleeIsGeneric)
    {
        inlineResult->Note(InlineObservation::CALLSITE_NONGENERIC_CALLS_GENERIC);
    }

    // Inspect callee's arguments (and the actual values at the callsite for them)
    if (pInlineInfo != nullptr)
    {
        // impInlineInitVars has already matched the IL arguments with the
        // call arguments and recorded their signature types.
        const unsigned firstArg = pInlineInfo->iciCall->gtArgs.HasThisPointer() ? 1 : 0;
        for (unsigned argNum = firstArg; argNum < pInlineInfo->argCnt; argNum++)
        {
            const InlLclVarInfo& lclInfo = pInlineInfo->lclVarInfo[argNum];
            GenTree*             argNode = pInlineInfo->inlArgInfo[argNum].arg->GetEarlyNode();

            if (varTypeIsStruct(lclInfo.lclTypeInfo))
            {
                inlineResult->Note(InlineObservation::CALLEE_ARG_STRUCT);
            }

            bool                 isExact   = false;
            bool                 isNonNull = false;
            CORINFO_CLASS_HANDLE argCls    = gtGetClassHandle(argNode, &isExact, &isNonNull);
            if (argCls != nullptr)
            {
                const bool isArgValueType = eeIsValueClass(argCls);
                // Exact class of the arg is known
                if (isExact && !isArgValueType)
                {
                    inlineResult->Note(InlineObservation::CALLSITE_ARG_EXACT_CLS);
                    if ((argCls != lclInfo.lclTypeHandle) && (lclInfo.lclTypeHandle != NO_CLASS_HANDLE))
                    {
                        // .. but the signature accepts a less concrete type.
                        inlineResult->Note(InlineObservation::CALLSITE_ARG_EXACT_CLS_SIG_IS_NOT);
                    }
                }
                // Arg is a reference type in the signature and a boxed value type was passed.
                else if (isArgValueType && (lclInfo.lclTypeInfo == TYP_REF))
                {
                    inlineResult->Note(InlineObservation::CALLSITE_ARG_BOXED);
                }
            }

            if (argNode->OperIsConst())
            {
                inlineResult->Note(InlineObservation::CALLSITE_ARG_CONST);
            }
        }
    }
    else
    {
        CORINFO_SIG_INFO*       sig    = &info.compMethodInfo->args;
        CORINFO_ARG_LIST_HANDLE sigArg = sig->args;
        for (unsigned i = 0; i < sig->numArgs; i++, sigArg = info.compCompHnd->getArgNext(sigArg))
        {
            CORINFO_CLASS_HANDLE sigClass;
            if (strip(info.compCompHnd->getArgType(sig, sigArg, &sigClass)) == CORINFO_TYPE_VALUECLASS)
            {
                inlineResult->Note(InlineObservation::CALLEE_ARG_STRUCT);
            }
        }
    }

    // Note if the callee's return type is a value type
    if (info.compMethodInfo->args.retType == CORINFO_TYPE_VALUECLASS)
    {
        inlineResult->Note(InlineObservation::CALLEE_RETURNS_STRUCT);
    }

    // Note if the callee's class is a promotable struct
    if ((info.compClassAttr & CORINFO_FLG_VALUECLASS) != 0)
    {
        assert(structPromotionHelper != nullptr);
        if (structPromotionHelper->CanPromoteStructType(info.compClassHnd))
        {
            inlineResult->Note(InlineObservation::CALLEE_CLASS_PROMOTABLE);
        }
        inlineResult->Note(InlineObservation::CALLEE_CLASS_VALUETYPE);
    }

#ifdef FEATURE_SIMD

    // Note if this method is has SIMD args or return value
    if (pInlineInfo != nullptr && pInlineInfo->hasSIMDTypeArgLocalOrReturn)
    {
        inlineResult->Note(InlineObservation::CALLEE_HAS_SIMD);
    }

#endif // FEATURE_SIMD

    // Roughly classify callsite frequency.
    InlineCallsiteFrequency frequency = InlineCallsiteFrequency::UNUSED;

    // If this is a prejit root, or a maximally hot block...
    if ((pInlineInfo == nullptr) || (pInlineInfo->iciBlock->isMaxBBWeight()))
    {
        frequency = InlineCallsiteFrequency::HOT;
    }
    // No training data.  Look for loop-like things.
    // We consider a recursive call loop-like.  Do not give the inlining boost to the method itself.
    // However, give it to things nearby.
    else if (pInlineInfo->iciBlock->HasFlag(BBF_BACKWARD_JUMP) &&
             (pInlineInfo->fncHandle != pInlineInfo->inlineCandidateInfo->ilCallerHandle))
    {
        frequency = InlineCallsiteFrequency::LOOP;
    }
    else if (pInlineInfo->iciBlock->hasProfileWeight() && (pInlineInfo->iciBlock->bbWeight > BB_ZERO_WEIGHT))
    {
        frequency = InlineCallsiteFrequency::WARM;
    }
    // Now modify the multiplier based on where we're called from.
    else if (pInlineInfo->iciBlock->isRunRarely() || ((info.compFlags & FLG_CCTOR) == FLG_CCTOR))
    {
        frequency = InlineCallsiteFrequency::RARE;
    }
    else
    {
        frequency = InlineCallsiteFrequency::BORING;
    }

    // Also capture the block weight of the call site.
    //
    // In the prejit root case, assume at runtime there might be a hot call site
    // for this method, so we won't prematurely conclude this method should never
    // be inlined.
    //
    weight_t weight = 0;

    if (pInlineInfo != nullptr)
    {
        weight = pInlineInfo->iciBlock->bbWeight;
    }
    else
    {
        const weight_t prejitHotCallerWeight = 1000000.0;
        weight                               = prejitHotCallerWeight;
    }

    inlineResult->NoteInt(InlineObservation::CALLSITE_FREQUENCY, static_cast<int>(frequency));
    inlineResult->NoteInt(InlineObservation::CALLSITE_WEIGHT, (int)(weight));

    bool   hasProfile  = false;
    double profileFreq = 0.0;

    // If the call site has profile data, report the relative frequency of the site.
    //
    if ((pInlineInfo != nullptr) && rootCompiler->fgHaveSufficientProfileWeights())
    {
        const weight_t callSiteWeight = pInlineInfo->iciBlock->bbWeight;
        const weight_t entryWeight    = rootCompiler->fgCalledCount;
        profileFreq                   = fgProfileWeightsEqual(entryWeight, 0.0) ? 0.0 : callSiteWeight / entryWeight;
        hasProfile                    = true;

        assert(callSiteWeight >= 0);
        assert(entryWeight >= 0);
    }
    else if (pInlineInfo == nullptr)
    {
        // Simulate a hot callsite for PrejitRoot mode.
        hasProfile  = true;
        profileFreq = 1.0;
    }

    inlineResult->NoteBool(InlineObservation::CALLSITE_HAS_PROFILE_WEIGHTS, hasProfile);
    inlineResult->NoteDouble(InlineObservation::CALLSITE_PROFILE_FREQUENCY, profileFreq);
}

//------------------------------------------------------------------------
// impCanInlineIL: screen inline candate based on info from the method header
//
// Arguments:
//   fncHandle -- inline candidate method
//   methInfo -- method info from VM
//   forceInline -- true if method is marked with AggressiveInlining
//   inlineResult -- ongoing inline evaluation
//
void Compiler::impCanInlineIL(CORINFO_METHOD_HANDLE fncHandle,
                              CORINFO_METHOD_INFO*  methInfo,
                              bool                  forceInline,
                              InlineResult*         inlineResult)
{
    unsigned codeSize = methInfo->ILCodeSize;

    // We shouldn't have made up our minds yet...
    assert(!inlineResult->IsDecided());

    if (methInfo->EHcount > 0)
    {
        if (!opts.compInlineMethodsWithEH)
        {
            inlineResult->NoteFatal(InlineObservation::CALLEE_HAS_EH);
            return;
        }
    }

    if ((methInfo->ILCode == nullptr) || (codeSize == 0))
    {
        inlineResult->NoteFatal(InlineObservation::CALLEE_HAS_NO_BODY);
        return;
    }

    // For now we don't inline varargs (import code can't handle it)

    if (methInfo->args.isVarArg())
    {
        inlineResult->NoteFatal(InlineObservation::CALLEE_HAS_MANAGED_VARARGS);
        return;
    }

    // Reject if it has too many locals.
    // This is currently an implementation limit due to fixed-size arrays in the
    // inline info, rather than a performance heuristic.

    inlineResult->NoteInt(InlineObservation::CALLEE_NUMBER_OF_LOCALS, methInfo->locals.numArgs);

    if (methInfo->locals.numArgs > MAX_INL_LCLS)
    {
        inlineResult->NoteFatal(InlineObservation::CALLEE_TOO_MANY_LOCALS);
        return;
    }

    // Make sure there aren't too many arguments.
    // This is currently an implementation limit due to fixed-size arrays in the
    // inline info, rather than a performance heuristic.

    inlineResult->NoteInt(InlineObservation::CALLEE_NUMBER_OF_ARGUMENTS, methInfo->args.numArgs);

    if (methInfo->args.numArgs > MAX_INL_ARGS)
    {
        inlineResult->NoteFatal(InlineObservation::CALLEE_TOO_MANY_ARGUMENTS);
        return;
    }

    // Note force inline state

    inlineResult->NoteBool(InlineObservation::CALLEE_IS_FORCE_INLINE, forceInline);

    // Note IL code size

    inlineResult->NoteInt(InlineObservation::CALLEE_IL_CODE_SIZE, codeSize);

    if (inlineResult->IsFailure())
    {
        return;
    }

    // Make sure maxstack is not too big

    inlineResult->NoteInt(InlineObservation::CALLEE_MAXSTACK, methInfo->maxStack);

    if (inlineResult->IsFailure())
    {
        return;
    }
}

//------------------------------------------------------------------------
// impInlineRecordArgInfo: record information about an inline candidate argument
//
// Arguments:
//   pInlineInfo - inline info for the inline candidate
//   arg - the caller argument
//   argInfo - Structure to record information into
//   inlineResult - result of ongoing inline evaluation
//
// Notes:
//
//   Checks for various inline blocking conditions and makes notes in
//   the inline info arg table about the properties of the actual. These
//   properties are used later by impInlineFetchArg to determine how best to
//   pass the argument into the inlinee.

void Compiler::impInlineRecordArgInfo(InlineInfo*   pInlineInfo,
                                      CallArg*      arg,
                                      InlArgInfo*   argInfo,
                                      InlineResult* inlineResult)
{
    argInfo->arg       = arg;
    GenTree* curArgVal = arg->GetNode();

    assert(!curArgVal->OperIs(GT_RET_EXPR));

    GenTree*   lclVarTree;
    const bool isAddressInLocal = impIsAddressInLocal(curArgVal, &lclVarTree);
    if (isAddressInLocal)
    {
        LclVarDsc* varDsc = lvaGetDesc(lclVarTree->AsLclVarCommon());

        if (varTypeIsStruct(varDsc))
        {
            argInfo->argIsByRefToStructLocal = true;
#ifdef FEATURE_SIMD
            if (varTypeIsSIMD(varDsc))
            {
                pInlineInfo->hasSIMDTypeArgLocalOrReturn = true;
            }
#endif // FEATURE_SIMD
        }

        // Spilling code relies on correct aliasability annotations.
        assert(varDsc->lvHasLdAddrOp || varDsc->IsAddressExposed());
    }

    if (curArgVal->gtFlags & GTF_ALL_EFFECT)
    {
        argInfo->argHasGlobRef = (curArgVal->gtFlags & GTF_GLOB_REF) != 0;
        argInfo->argHasSideEff = (curArgVal->gtFlags & GTF_OBS_EFFECT) != 0;
    }

    if (curArgVal->OperIs(GT_LCL_VAR))
    {
        argInfo->argIsLclVar = true;
    }

    argInfo->argIsThis = arg->GetWellKnownArg() == WellKnownArg::ThisPointer;

    if (impIsInvariant(curArgVal))
    {
        argInfo->argIsInvariant = true;
        if (argInfo->argIsThis && curArgVal->OperIs(GT_CNS_INT) && (curArgVal->AsIntCon()->IconValue() == 0))
        {
            // Abort inlining at this call site
            inlineResult->NoteFatal(InlineObservation::CALLSITE_ARG_HAS_NULL_THIS);
            return;
        }
    }
    else if (gtIsTypeof(curArgVal))
    {
        argInfo->argIsInvariant = true;
        argInfo->argHasSideEff  = false;
    }

    bool isExact        = false;
    bool isNonNull      = false;
    argInfo->argIsExact = (gtGetClassHandle(curArgVal, &isExact, &isNonNull) != NO_CLASS_HANDLE) && isExact;

    // If the arg is a local that is address-taken, we can't safely
    // directly substitute it into the inlinee.
    //
    // Previously we'd accomplish this by setting "argHasLdargaOp" but
    // that has a stronger meaning: that the arg value can change in
    // the method body. Using that flag prevents type propagation,
    // which is safe in this case.
    //
    // Instead mark the arg as having a caller local ref.
    if (!argInfo->argIsInvariant && gtHasLocalsWithAddrOp(curArgVal))
    {
        argInfo->argHasCallerLocalRef = true;
    }

#ifdef DEBUG
    if (verbose)
    {
        if (arg->GetWellKnownArg() != WellKnownArg::None)
        {
            printf("%s:", getWellKnownArgName(arg->GetWellKnownArg()));
        }
        else
        {
            printf("IL argument #%u:", pInlineInfo->iciCall->gtArgs.GetUserIndex(arg));
        }
        if (argInfo->argIsLclVar)
        {
            printf(" is a local var");
        }
        if (argInfo->argIsInvariant)
        {
            printf(" is a constant or invariant");
        }
        if (argInfo->argHasGlobRef)
        {
            printf(" has global refs");
        }
        if (argInfo->argHasCallerLocalRef)
        {
            printf(" has caller local ref");
        }
        if (argInfo->argHasSideEff)
        {
            printf(" has side effects");
        }
        if (argInfo->argHasLdargaOp)
        {
            printf(" has ldarga effect");
        }
        if (argInfo->argHasStargOp)
        {
            printf(" has starg effect");
        }
        if (argInfo->argIsByRefToStructLocal)
        {
            printf(" is byref to a struct local");
        }

        printf("\n");
        gtDispTree(curArgVal);
        printf("\n");
    }
#endif
}

//------------------------------------------------------------------------
// impInlineInitVars: setup inline information for inlinee args and locals
//
// Arguments:
//    pInlineInfo - inline info for the inline candidate
//
// Notes:
//    This method primarily adds caller-supplied info to the inlArgInfo
//    and sets up the lclVarInfo table.
//
//    For args, the inlArgInfo records properties of the actual argument
//    including the tree node that produces the arg value. This node is
//    usually the tree node present at the call, but may also differ in
//    various ways:
//    - when the call arg is a GT_RET_EXPR, we search back through the ret
//      expr chain for the actual node. Note this will either be the original
//      call (which will be a failed inline by this point), or the return
//      expression from some set of inlines.
//    - when argument type casting is needed the necessary casts are added
//      around the argument node.
//    - if an argument can be simplified by folding then the node here is the
//      folded value.
//
//   The method may make observations that lead to marking this candidate as
//   a failed inline. If this happens the initialization is abandoned immediately
//   to try and reduce the jit time cost for a failed inline.
//
void Compiler::impInlineInitVars(InlineInfo* pInlineInfo)
{
    assert(!compIsForInlining());

    GenTreeCall*         call         = pInlineInfo->iciCall;
    CORINFO_METHOD_INFO* methInfo     = &pInlineInfo->inlineCandidateInfo->methInfo;
    unsigned             clsAttr      = pInlineInfo->inlineCandidateInfo->clsAttr;
    InlArgInfo*          inlArgInfo   = pInlineInfo->inlArgInfo;
    InlLclVarInfo*       lclVarInfo   = pInlineInfo->lclVarInfo;
    InlineResult*        inlineResult = pInlineInfo->inlineResult;

    /* init the argument struct */
    memset(inlArgInfo, 0, (MAX_INL_ARGS + 1) * sizeof(inlArgInfo[0]));
    for (unsigned i = 0; i <= MAX_INL_ARGS; i++)
    {
        inlArgInfo[i].argTmpNum = BAD_VAR_NUM;
    }

    pInlineInfo->argCnt = pInlineInfo->inlineCandidateInfo->methInfo.args.totalILArgs();
    unsigned ilArgCnt   = 0;
    for (CallArg& arg : call->gtArgs.Args())
    {
        InlArgInfo* argInfo;
        if (arg.IsUserArg())
        {
            assert(ilArgCnt < pInlineInfo->argCnt);
            argInfo = &inlArgInfo[ilArgCnt++];
        }
        else if (arg.GetWellKnownArg() == WellKnownArg::InstParam)
        {
            pInlineInfo->inlInstParamArgInfo = argInfo = new (this, CMK_Inlining) InlArgInfo{};
        }
        else
        {
            continue;
        }

        arg.SetEarlyNode(gtFoldExpr(arg.GetEarlyNode()));
        impInlineRecordArgInfo(pInlineInfo, &arg, argInfo, inlineResult);

        if (inlineResult->IsFailure())
        {
            return;
        }
    }

    assert(ilArgCnt == pInlineInfo->argCnt);

#ifdef FEATURE_SIMD
    bool foundSIMDType = pInlineInfo->hasSIMDTypeArgLocalOrReturn;
#endif // FEATURE_SIMD

    /* We have typeless opcodes, get type information from the signature */

    CallArg* thisArg = call->gtArgs.GetThisArg();
    if (thisArg != nullptr)
    {
        bool                 isValueClassThis = ((clsAttr & CORINFO_FLG_VALUECLASS) != 0);
        var_types            sigType          = isValueClassThis ? TYP_BYREF : TYP_REF;
        CORINFO_CLASS_HANDLE sigThisClass     = pInlineInfo->inlineCandidateInfo->clsHandle;

        lclVarInfo[0].lclTypeInfo    = sigType;
        lclVarInfo[0].lclTypeHandle  = isValueClassThis ? NO_CLASS_HANDLE : sigThisClass;
        lclVarInfo[0].lclHasLdlocaOp = false;

#ifdef FEATURE_SIMD
        // We always want to check isSIMDClass, since we want to set foundSIMDType (to increase
        // the inlining multiplier) for anything in that assembly.
        // But we only need to normalize it if it is a TYP_STRUCT
        // (which we need to do even if we have already set foundSIMDType).
        if (!foundSIMDType && isValueClassThis && isSIMDorHWSIMDClass(sigThisClass))
        {
            foundSIMDType = true;
        }
#endif // FEATURE_SIMD

        GenTree* thisArgNode = thisArg->GetEarlyNode();

        assert(varTypeIsGC(thisArgNode->TypeGet()) || // "this" is managed
               (thisArgNode->TypeIs(TYP_I_IMPL) &&    // "this" is unmgd but the method's class doesnt care
                isValueClassThis));

        if (genActualType(thisArgNode) != genActualType(sigType))
        {
            if (sigType == TYP_REF)
            {
                /* The argument cannot be bashed into a ref (see bug 750871) */
                inlineResult->NoteFatal(InlineObservation::CALLSITE_ARG_NO_BASH_TO_REF);
                return;
            }

            /* This can only happen with byrefs <-> ints/shorts */

            assert(sigType == TYP_BYREF);
            assert((genActualType(thisArgNode) == TYP_I_IMPL) || thisArgNode->TypeIs(TYP_BYREF));
        }
    }

    /* Init the types of the arguments and make sure the types
     * from the trees match the types in the signature */

    CORINFO_ARG_LIST_HANDLE argLst;
    argLst = methInfo->args.args;

    // TODO-ARGS: We can presumably just use type info stored in CallArgs
    // instead of reiterating the signature.
    unsigned i;
    for (i = (thisArg ? 1 : 0); i < ilArgCnt; i++, argLst = info.compCompHnd->getArgNext(argLst))
    {
        CORINFO_CLASS_HANDLE argSigClass;
        CorInfoType          argSigJitType = strip(info.compCompHnd->getArgType(&methInfo->args, argLst, &argSigClass));
        var_types            sigType       = TypeHandleToVarType(argSigJitType, argSigClass);

#ifdef FEATURE_SIMD
        // If this is a SIMD class (i.e. in the SIMD assembly), then we will consider that we've
        // found a SIMD type, even if this may not be a type we recognize (the assumption is that
        // it is likely to use a SIMD type, and therefore we want to increase the inlining multiplier).
        if (!foundSIMDType && varTypeIsStruct(sigType) && isSIMDorHWSIMDClass(argSigClass))
        {
            foundSIMDType = true;
        }
#endif // FEATURE_SIMD

        lclVarInfo[i].lclHasLdlocaOp = false;
        lclVarInfo[i].lclTypeInfo    = sigType;
        if (sigType == TYP_REF)
        {
            lclVarInfo[i].lclTypeHandle = eeGetArgClass(&methInfo->args, argLst);
        }
        else if (varTypeIsStruct(sigType))
        {
            lclVarInfo[i].lclTypeHandle = argSigClass;
        }

        // Does the tree type match the signature type?

        GenTree* inlArgNode = inlArgInfo[i].arg->GetNode();

        if (sigType == inlArgNode->gtType)
        {
            continue;
        }

        assert(impCheckImplicitArgumentCoercion(sigType, inlArgNode->gtType));
        assert(!varTypeIsStruct(inlArgNode->gtType) && !varTypeIsStruct(sigType));

        // In valid IL, this can only happen for short integer types or byrefs <-> [native] ints,
        // but in bad IL cases with caller-callee signature mismatches we can see other types.
        // Intentionally reject cases with mismatches so the jit is more flexible when
        // encountering bad IL.

        bool isPlausibleTypeMatch = (genActualType(sigType) == genActualType(inlArgNode->gtType)) ||
                                    (genActualTypeIsIntOrI(sigType) && inlArgNode->TypeIs(TYP_BYREF)) ||
                                    (sigType == TYP_BYREF && genActualTypeIsIntOrI(inlArgNode->gtType));

        if (!isPlausibleTypeMatch)
        {
            inlineResult->NoteFatal(InlineObservation::CALLSITE_ARG_TYPES_INCOMPATIBLE);
            return;
        }

        // The same size but different type of the arguments.
        GenTree** pInlArgNode = &inlArgInfo[i].arg->EarlyNodeRef();

        // Is it a narrowing or widening cast?
        // Widening casts are ok since the value computed is already
        // normalized to an int (on the IL stack)
        if (genTypeSize(inlArgNode) >= genTypeSize(sigType))
        {
            if ((sigType != TYP_BYREF) && inlArgNode->TypeIs(TYP_BYREF))
            {
                assert(varTypeIsIntOrI(sigType));

                /* If possible bash the BYREF to an int */
                if (inlArgNode->OperIs(GT_LCL_ADDR))
                {
                    inlArgNode->gtType = TYP_I_IMPL;
                }
                else
                {
                    // Arguments 'int <- byref' cannot be changed
                    inlineResult->NoteFatal(InlineObservation::CALLSITE_ARG_NO_BASH_TO_INT);
                    return;
                }
            }
            else if (genTypeSize(sigType) < TARGET_POINTER_SIZE)
            {
                // Narrowing cast.
                if (inlArgNode->OperIs(GT_LCL_VAR))
                {
                    const unsigned lclNum = inlArgNode->AsLclVarCommon()->GetLclNum();
                    if (!lvaTable[lclNum].lvNormalizeOnLoad() && sigType == lvaGetRealType(lclNum))
                    {
                        // We don't need to insert a cast here as the variable
                        // was assigned a normalized value of the right type.
                        continue;
                    }
                }

                inlArgNode = gtNewCastNode(TYP_INT, inlArgNode, false, sigType);

                inlArgInfo[i].argIsLclVar = false;
                // Try to fold the node in case we have constant arguments.
                if (inlArgInfo[i].argIsInvariant)
                {
                    inlArgNode = gtFoldExpr(inlArgNode);
                }
                *pInlArgNode = inlArgNode;
            }
#ifdef TARGET_64BIT
            else if (genTypeSize(genActualType(inlArgNode->gtType)) < genTypeSize(sigType))
            {
                // This should only happen for int -> native int widening
                inlArgNode = gtNewCastNode(genActualType(sigType), inlArgNode, false, sigType);

                inlArgInfo[i].argIsLclVar = false;

                // Try to fold the node in case we have constant arguments.
                if (inlArgInfo[i].argIsInvariant)
                {
                    inlArgNode = gtFoldExpr(inlArgNode);
                }
                *pInlArgNode = inlArgNode;
            }
#endif // TARGET_64BIT
        }
    }

    /* Init the types of the local variables */

    CORINFO_ARG_LIST_HANDLE localsSig;
    localsSig = methInfo->locals.args;

    for (i = 0; i < methInfo->locals.numArgs; i++)
    {
        CORINFO_CLASS_HANDLE sigClass;
        ClassLayout*         layout;
        CorInfoTypeWithMod   sigJitTypeWithMod = info.compCompHnd->getArgType(&methInfo->locals, localsSig, &sigClass);
        var_types            type              = TypeHandleToVarType(strip(sigJitTypeWithMod), sigClass, &layout);
        bool                 isPinned          = (sigJitTypeWithMod & ~CORINFO_TYPE_MASK) != 0;

        lclVarInfo[i + ilArgCnt].lclHasLdlocaOp = false;
        lclVarInfo[i + ilArgCnt].lclTypeInfo    = type;
        if (type == TYP_REF)
        {
            lclVarInfo[i + ilArgCnt].lclTypeHandle = eeGetArgClass(&methInfo->locals, localsSig);
        }
        else if (varTypeIsStruct(type))
        {
            lclVarInfo[i + ilArgCnt].lclTypeHandle = sigClass;
        }

        if (varTypeIsGC(type))
        {
            if (isPinned)
            {
                JITDUMP("Inlinee local #%02u is pinned\n", i);
                lclVarInfo[i + ilArgCnt].lclIsPinned = true;

                // Pinned locals may cause inlines to fail.
                inlineResult->Note(InlineObservation::CALLEE_HAS_PINNED_LOCALS);
                if (inlineResult->IsFailure())
                {
                    return;
                }
            }

            pInlineInfo->numberOfGcRefLocals++;
        }
        else if (isPinned)
        {
            JITDUMP("Ignoring pin on inlinee local #%02u -- not a GC type\n", i);
        }

        // If this local is a struct type with GC fields, inform the inliner. It may choose to bail
        // out on the inline.
        if ((type == TYP_STRUCT) && layout->HasGCPtr())
        {
            inlineResult->Note(InlineObservation::CALLEE_HAS_GC_STRUCT);
            if (inlineResult->IsFailure())
            {
                return;
            }

            // Do further notification in the case where the call site is rare; some policies do
            // not track the relative hotness of call sites for "always" inline cases.
            if (pInlineInfo->iciBlock->isRunRarely())
            {
                inlineResult->Note(InlineObservation::CALLSITE_RARE_GC_STRUCT);
                if (inlineResult->IsFailure())
                {
                    return;
                }
            }
        }

#ifdef FEATURE_SIMD
        if (!foundSIMDType && varTypeIsStruct(type) && isSIMDorHWSIMDClass(sigClass))
        {
            foundSIMDType = true;
        }
#endif // FEATURE_SIMD

        localsSig = info.compCompHnd->getArgNext(localsSig);
    }

#ifdef FEATURE_SIMD
    if (!foundSIMDType && (call->AsCall()->gtRetClsHnd != nullptr) && isSIMDorHWSIMDClass(call->AsCall()->gtRetClsHnd))
    {
        foundSIMDType = true;
    }

    pInlineInfo->hasSIMDTypeArgLocalOrReturn = foundSIMDType;
#endif // FEATURE_SIMD
}

//------------------------------------------------------------------------
// impInlineFetchLocal: get a local var that represents an inlinee local
//
// Arguments:
//    lclNum -- number of the inlinee local
//    reason -- debug string describing purpose of the local var
//
// Returns:
//    Number of the local to use
//
// Notes:
//    This method is invoked only for locals actually used in the
//    inlinee body.
//
//    Allocates a new temp if necessary, and copies key properties
//    over from the inlinee local var info.

unsigned Compiler::impInlineFetchLocal(unsigned lclNum DEBUGARG(const char* reason))
{
    assert(compIsForInlining());
    assert(lclNum < info.compMethodInfo->locals.numArgs);
    assert(lclNum < MAX_INL_LCLS);

    unsigned tmpNum = impInlineInfo->lclTmpNum[lclNum];

    if (tmpNum == BAD_VAR_NUM)
    {
        const InlLclVarInfo& inlineeLocal = impInlineInfo->lclVarInfo[lclNum + impInlineInfo->argCnt];
        const var_types      lclTyp       = inlineeLocal.lclTypeInfo;

        // The lifetime of this local might span multiple BBs.
        // So it is a long lifetime local.
        impInlineInfo->lclTmpNum[lclNum] = tmpNum = lvaGrabTemp(false DEBUGARG(reason));

        // Copy over key info
        lvaTable[tmpNum].lvType                 = lclTyp;
        lvaTable[tmpNum].lvHasLdAddrOp          = inlineeLocal.lclHasLdlocaOp;
        lvaTable[tmpNum].lvPinned               = inlineeLocal.lclIsPinned;
        lvaTable[tmpNum].lvHasILStoreOp         = inlineeLocal.lclHasStlocOp;
        lvaTable[tmpNum].lvHasMultipleILStoreOp = inlineeLocal.lclHasMultipleStlocOp;

        assert(lvaTable[tmpNum].lvSingleDef == 0);

        lvaTable[tmpNum].lvSingleDef = !inlineeLocal.lclHasMultipleStlocOp && !inlineeLocal.lclHasLdlocaOp;
        if (lvaTable[tmpNum].lvSingleDef)
        {
            JITDUMP("Marked V%02u as a single def temp\n", tmpNum);
        }

        // Copy over class handle for ref types. Note this may be a
        // shared type -- someday perhaps we can get the exact
        // signature and pass in a more precise type.
        if (lclTyp == TYP_REF)
        {
            lvaSetClass(tmpNum, inlineeLocal.lclTypeHandle);
        }

        if (varTypeIsStruct(lclTyp))
        {
            lvaSetStruct(tmpNum, inlineeLocal.lclTypeHandle, true /* unsafe value cls check */);
        }

#ifdef DEBUG
        // Sanity check that we're properly prepared for gc ref locals.
        if (varTypeIsGC(lclTyp))
        {
            // Since there are gc locals we should have seen them earlier
            // and if there was a return value, set up the spill temp.
            assert(impInlineInfo->HasGcRefLocals());
            assert((info.compRetNativeType == TYP_VOID) || fgNeedReturnSpillTemp());
        }
        else
        {
            // Make sure all pinned locals count as gc refs.
            assert(!inlineeLocal.lclIsPinned);
        }
#endif // DEBUG
    }

    return tmpNum;
}

//------------------------------------------------------------------------
// impInlineFetchArg: return tree node for argument value in an inlinee
//
// Arguments:
//    argInfo -- argument info for inlinee
//    lclInfo -- var info for inlinee
//
// Returns:
//    Tree for the argument's value. Often an inlinee-scoped temp
//    GT_LCL_VAR but can be other tree kinds, if the argument
//    expression from the caller can be directly substituted into the
//    inlinee body.
//
// Notes:
//    Must be used only for arguments -- use impInlineFetchLocal for
//    inlinee locals.
//
//    Direct substitution is performed when the formal argument cannot
//    change value in the inlinee body (no starg or ldarga), and the
//    actual argument expression's value cannot be changed if it is
//    substituted it into the inlinee body.
//
//    Even if an inlinee-scoped temp is returned here, it may later be
//    "bashed" to a caller-supplied tree when arguments are actually
//    passed (see fgInlinePrependStatements). Bashing can happen if
//    the argument ends up being single use and other conditions are
//    met. So the contents of the tree returned here may not end up
//    being the ones ultimately used for the argument.
//
//    This method will side effect inlArgInfo. It should only be called
//    for actual uses of the argument in the inlinee.
//
GenTree* Compiler::impInlineFetchArg(InlArgInfo& argInfo, const InlLclVarInfo& lclInfo)
{
    // Cache the relevant arg and lcl info for this argument.
    // We will modify argInfo but not lclVarInfo.
    const bool      argCanBeModified = argInfo.argHasLdargaOp || argInfo.argHasStargOp;
    const var_types lclTyp           = lclInfo.lclTypeInfo;
    GenTree*        op1              = nullptr;

    GenTree* argNode = argInfo.arg->GetNode();
    assert(!argNode->OperIs(GT_RET_EXPR));

    // For TYP_REF args, if the argNode doesn't have any class information
    // we will lose some type info if we directly substitute it.
    // We can at least rely on the declared type of the arg here.
    //
    bool argLosesTypeInfo = false;
    if (argNode->TypeIs(TYP_REF))
    {
        bool                 isExact;
        bool                 isNeverNull;
        CORINFO_CLASS_HANDLE argClass = gtGetClassHandle(argNode, &isExact, &isNeverNull);

        argLosesTypeInfo = (argClass == NO_CLASS_HANDLE);
    }

    if (argInfo.argIsInvariant && !argCanBeModified)
    {
        // Directly substitute constants or addresses of locals
        //
        // Clone the constant. Note that we cannot directly use
        // argNode in the trees even if !argInfo.argIsUsed as this
        // would introduce aliasing between inlArgInfo[].argNode and
        // impInlineExpr. Then gtFoldExpr() could change it, causing
        // further references to the argument working off of the
        // bashed copy.
        op1 = gtCloneExpr(argNode);
        assert(op1 != nullptr);
        argInfo.argTmpNum = BAD_VAR_NUM;

        // We may need to retype to ensure we match the callee's view of the type.
        // Otherwise callee-pass throughs of arguments can create return type
        // mismatches that block inlining.
        //
        // Note argument type mismatches that prevent inlining should
        // have been caught in impInlineInitVars.
        if (op1->TypeGet() != lclTyp)
        {
            op1->gtType = genActualType(lclTyp);
        }
    }
    else if (argInfo.argIsLclVar && !argCanBeModified && !argInfo.argHasCallerLocalRef && !argLosesTypeInfo)
    {
        // Directly substitute unaliased caller locals for args that cannot be modified
        //
        // Use the caller-supplied node if this is the first use.
        op1                = argNode;
        unsigned argLclNum = op1->AsLclVarCommon()->GetLclNum();
        argInfo.argTmpNum  = argLclNum;

        // Use an equivalent copy if this is the second or subsequent
        // use.
        //
        // Note argument type mismatches that prevent inlining should
        // have been caught in impInlineInitVars. If inlining is not prevented
        // but a cast is necessary, we similarly expect it to have been inserted then.
        // So here we may have argument type mismatches that are benign, for instance
        // passing a TYP_SHORT local (eg. normalized-on-load) as a TYP_INT arg.
        // The exception is when the inlining means we should start tracking the argument.
        if (argInfo.argIsUsed || ((lclTyp == TYP_BYREF) && !op1->TypeIs(TYP_BYREF)))
        {
            assert(op1->OperIs(GT_LCL_VAR));

            // Create a new lcl var node - remember the argument lclNum
            op1 = impCreateLocalNode(argLclNum DEBUGARG(op1->AsLclVar()->gtLclILoffs));
            // Start tracking things as a byref if the parameter is a byref.
            if (lclTyp == TYP_BYREF)
            {
                op1->gtType = TYP_BYREF;
            }
        }
    }
    else if (argInfo.argIsByRefToStructLocal && !argInfo.argHasStargOp)
    {
        /* Argument is a by-ref address to a struct, a normed struct, or its field.
           In these cases, don't spill the byref to a local, simply clone the tree and use it.
           This way we will increase the chance for this byref to be optimized away by
           a subsequent "dereference" operation.

           From Dev11 bug #139955: Argument node can also be TYP_I_IMPL if we've bashed the tree
           (in impInlineInitVars()), if the arg has argHasLdargaOp as well as argIsByRefToStructLocal.
           For example, if the caller is:
                ldloca.s   V_1  // V_1 is a local struct
                call       void Test.ILPart::RunLdargaOnPointerArg(int32*)
           and the callee being inlined has:
                .method public static void  RunLdargaOnPointerArg(int32* ptrToInts) cil managed
                    ldarga.s   ptrToInts
                    call       void Test.FourInts::NotInlined_SetExpectedValuesThroughPointerToPointer(int32**)
           then we change the argument tree (of "ldloca.s V_1") to TYP_I_IMPL to match the callee signature. We'll
           soon afterwards reject the inlining anyway, since the tree we return isn't a GT_LCL_VAR.
        */
        assert(argNode->TypeIs(TYP_BYREF, TYP_I_IMPL));
        op1 = gtCloneExpr(argNode);
    }
    else
    {
        /* Argument is a complex expression - it must be evaluated into a temp */

        if (argInfo.argHasTmp)
        {
            assert(argInfo.argIsUsed);
            assert(argInfo.argTmpNum < lvaCount);

            /* Create a new lcl var node - remember the argument lclNum */
            op1 = gtNewLclvNode(argInfo.argTmpNum, genActualType(lclTyp));

            /* This is the second or later use of the this argument,
            so we have to use the temp (instead of the actual arg) */
            argInfo.argBashTmpNode = nullptr;
        }
        else
        {
            /* First time use */
            assert(!argInfo.argIsUsed);

            /* Reserve a temp for the expression.
             * Use a large size node as we may change it later */

            const unsigned tmpNum = lvaGrabTemp(true DEBUGARG("Inlining Arg"));

            lvaTable[tmpNum].lvType = lclTyp;

            // If arg can't be modified, mark it as single def.
            // For ref types, determine the class of the arg temp.
            if (!argCanBeModified)
            {
                assert(lvaTable[tmpNum].lvSingleDef == 0);
                lvaTable[tmpNum].lvSingleDef = 1;
                JITDUMP("Marked V%02u as a single def temp\n", tmpNum);

                if (lclTyp == TYP_REF)
                {
                    // Use argNode type (when it exists) or lclInfo type
                    lvaSetClass(tmpNum, argNode, lclInfo.lclTypeHandle);
                }
            }
            else
            {
                if (lclTyp == TYP_REF)
                {
                    // Arg might be modified. Use the declared type of the argument.
                    lvaSetClass(tmpNum, lclInfo.lclTypeHandle);
                }
            }

            assert(!lvaTable[tmpNum].IsAddressExposed());
            if (argInfo.argHasLdargaOp)
            {
                lvaTable[tmpNum].lvHasLdAddrOp = 1;
            }

            if (varTypeIsStruct(lclTyp))
            {
                lvaSetStruct(tmpNum, lclInfo.lclTypeHandle, true /* unsafe value cls check */);
            }

            argInfo.argHasTmp = true;
            argInfo.argTmpNum = tmpNum;

            // If we require strict exception order, then arguments must
            // be evaluated in sequence before the body of the inlined method.
            // So we need to evaluate them to a temp.
            // Also, if arguments have global or local references, we need to
            // evaluate them to a temp before the inlined body as the
            // inlined body may be modifying the global ref.
            // TODO-1stClassStructs: We currently do not reuse an existing lclVar
            // if it is a struct, because it requires some additional handling.

            if ((!varTypeIsStruct(lclTyp) && !argInfo.argHasSideEff && !argInfo.argHasGlobRef &&
                 !argInfo.argHasCallerLocalRef))
            {
                /* Get a *LARGE* LCL_VAR node */
                op1 = gtNewLclLNode(tmpNum, genActualType(lclTyp));

                /* Record op1 as the very first use of this argument.
                If there are no further uses of the arg, we may be
                able to use the actual arg node instead of the temp.
                If we do see any further uses, we will clear this. */
                argInfo.argBashTmpNode = op1;
            }
            else
            {
                /* Get a small LCL_VAR node */
                op1 = gtNewLclvNode(tmpNum, genActualType(lclTyp));
                /* No bashing of this argument */
                argInfo.argBashTmpNode = nullptr;
            }
        }
    }

    // Mark this argument as used.
    argInfo.argIsUsed = true;

    return op1;
}

/******************************************************************************
 Is this the original "this" argument to the call being inlined?

 Note that we do not inline methods with "starg 0", and so we do not need to
 worry about it.
*/

bool Compiler::impInlineIsThis(GenTree* tree, InlArgInfo* inlArgInfo)
{
    assert(compIsForInlining());
    return (tree->OperIs(GT_LCL_VAR) && tree->AsLclVarCommon()->GetLclNum() == inlArgInfo[0].argTmpNum);
}

//-----------------------------------------------------------------------------
// impInlineIsGuaranteedThisDerefBeforeAnySideEffects: Check if a dereference in
// the inlinee can guarantee that the "this" pointer is non-NULL.
//
// Arguments:
//    additionalTree - a tree to check for side effects
//    additionalCallArgs - a list of call args to check for side effects
//    dereferencedAddress - address expression being dereferenced
//    inlArgInfo - inlinee argument information
//
// Notes:
//    If we haven't hit a branch or a side effect, and we are dereferencing
//    from 'this' to access a field or make GTF_CALL_NULLCHECK call,
//    then we can avoid a separate null pointer check.
//
//    The importer stack and current statement list are searched for side effects.
//    Trees that have been popped of the stack but haven't been appended to the
//    statement list and have to be checked for side effects may be provided via
//    additionalTree and additionalCallArgs.
//
bool Compiler::impInlineIsGuaranteedThisDerefBeforeAnySideEffects(GenTree*    additionalTree,
                                                                  CallArgs*   additionalCallArgs,
                                                                  GenTree*    dereferencedAddress,
                                                                  InlArgInfo* inlArgInfo)
{
    assert(compIsForInlining());
    assert(opts.OptEnabled(CLFLG_INLINING));

    BasicBlock* block = compCurBB;

    if (block != fgFirstBB)
    {
        return false;
    }

    if (!impInlineIsThis(dereferencedAddress, inlArgInfo))
    {
        return false;
    }

    // Stores to caller locals are observable by try and filter regions protecting the call site.
    const bool localStoresAreVisible = impInlineInfo->iciBlock->HasPotentialEHSuccs(impInlineRoot());
    auto       hasVisibleSideEffects = [localStoresAreVisible](GenTreeFlags flags) {
        return GTF_GLOBALLY_VISIBLE_SIDE_EFFECTS(flags) || (localStoresAreVisible && ((flags & GTF_ASG) != 0));
    };

    if ((additionalTree != nullptr) && hasVisibleSideEffects(additionalTree->gtFlags))
    {
        return false;
    }

    if (additionalCallArgs != nullptr)
    {
        for (CallArg& arg : additionalCallArgs->Args())
        {
            if (hasVisibleSideEffects(arg.GetEarlyNode()->gtFlags))
            {
                return false;
            }
        }
    }

    for (Statement* stmt : StatementList(impStmtList))
    {
        GenTree* expr = stmt->GetRootNode();
        if (hasVisibleSideEffects(expr->gtFlags))
        {
            return false;
        }
    }

    for (unsigned level = 0; level < stackState.esStackDepth; level++)
    {
        GenTreeFlags stackTreeFlags = stackState.esStack[level].val->gtFlags;
        if (hasVisibleSideEffects(stackTreeFlags))
        {
            return false;
        }
    }

    return true;
}

//------------------------------------------------------------------------
// impAllocateMethodPointerInfo: create methodPointerInfo into jit-allocated memory and init it.
//
// Arguments:
//    token - init value for the allocated token.
//    tokenConstrained - init value for the constraint associated with the token
//
// Return Value:
//    pointer to token into jit-allocated memory.
methodPointerInfo* Compiler::impAllocateMethodPointerInfo(const CORINFO_RESOLVED_TOKEN& token, mdToken tokenConstrained)
{
    methodPointerInfo* memory = getAllocator(CMK_ASTNode).allocate<methodPointerInfo>(1);
    memory->m_token           = token;
    memory->m_tokenConstraint = tokenConstrained;
    return memory;
}
