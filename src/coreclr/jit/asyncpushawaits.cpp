// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "jitpch.h"

namespace
{

template <typename T>
static bool Contains(const jitstd::vector<T>& vec, const T& value)
{
    for (const T& item : vec)
    {
        if (item == value)
        {
            return true;
        }
    }
    return false;
}

static GenTree** GetAwaitCallUse(Statement* stmt)
{
    GenTree** use = stmt->GetRootNodePointer();
    if ((*use)->OperIs(GT_STORE_LCL_VAR))
    {
        use = &(*use)->Data();
    }
    else if ((*use)->OperIs(GT_RETURN))
    {
        use = &(*use)->AsOp()->ReturnValueRef();
    }
    return ((*use != nullptr) && (*use)->IsCall()) ? use : nullptr;
}

static bool TryGetConstantInt(Compiler* comp, GenTree* node, int* outVal)
{
    if (node->IsIntegralConst())
    {
        *outVal = static_cast<int>(node->AsIntCon()->IconValue());
        return true;
    }

    if (comp->vnStore != nullptr)
    {
        ValueNum vn = comp->vnStore->VNConservativeNormalValue(node->gtVNPair);
        if ((vn != ValueNumStore::NoVN) && comp->vnStore->IsVNInt32Constant(vn))
        {
            *outVal = comp->vnStore->ConstantValue<int>(vn);
            return true;
        }
    }

    return false;
}

static bool IsNopTree(GenTree* tree)
{
    return tree->IsNothingNode() ||
           (tree->OperIs(GT_COMMA) && IsNopTree(tree->gtGetOp1()) && IsNopTree(tree->gtGetOp2()));
}

static bool IsJTrueOfAvailNode(BasicBlock*                   block,
                               Statement*                    stmt,
                               GenTreeAsyncResultAvailable** outAvail,
                               bool*                         outInvert)
{
    if (!block->KindIs(BBJ_COND) || (stmt != block->lastStmt()) || !stmt->GetRootNode()->OperIs(GT_JTRUE))
    {
        return false;
    }

    GenTree* cond = stmt->GetRootNode()->gtGetOp1();
    if (!cond->OperIs(GT_NE, GT_EQ))
    {
        return false;
    }

    GenTree* op1 = cond->gtGetOp1();
    GenTree* op2 = cond->gtGetOp2();
    if (op1->OperIs(GT_ASYNC_RESULT_AVAILABLE) && op2->IsIntegralConst(0))
    {
        *outAvail  = op1->AsAsyncResultAvailable();
        *outInvert = cond->OperIs(GT_EQ);
        return true;
    }
    if (op2->OperIs(GT_ASYNC_RESULT_AVAILABLE) && op1->IsIntegralConst(0))
    {
        *outAvail  = op2->AsAsyncResultAvailable();
        *outInvert = cond->OperIs(GT_EQ);
        return true;
    }
    return false;
}

static GenTree** FindFirstAvailNodeUse(Compiler* comp, Statement* stmt)
{
    struct Finder final : public GenTreeVisitor<Finder>
    {
        GenTree** FoundUse = nullptr;

        enum
        {
            DoPreOrder = true,
        };

        explicit Finder(Compiler* c)
            : GenTreeVisitor(c)
        {
        }

        Compiler::fgWalkResult PreOrderVisit(GenTree** use, GenTree* user)
        {
            if ((*use)->OperIs(GT_ASYNC_RESULT_AVAILABLE))
            {
                FoundUse = use;
                return Compiler::WALK_ABORT;
            }
            return Compiler::WALK_CONTINUE;
        }
    };

    Finder finder(comp);
    finder.WalkTree(stmt->GetRootNodePointer(), nullptr);
    return finder.FoundUse;
}

static GenTree* BuildRetAddrStore(
    Compiler* comp, GenTree* retAddr, var_types retType, ClassLayout* retLayout, unsigned srcLclNum)
{
    var_types loadType = varTypeIsStruct(retType) ? comp->lvaGetDesc(srcLclNum)->TypeGet() : genActualType(retType);
    GenTree*  srcLoad  = comp->gtNewLclvNode(srcLclNum, loadType);

    if (retAddr->OperIs(GT_LCL_ADDR) && (retAddr->AsLclFld()->GetLclOffs() == 0))
    {
        return comp->gtNewStoreLclVarNode(retAddr->AsLclVarCommon()->GetLclNum(), srcLoad);
    }

    if (varTypeIsStruct(retType))
    {
        assert(retLayout != nullptr);
        return comp->gtNewStoreBlkNode(retLayout, retAddr, srcLoad);
    }

    return comp->gtNewStoreIndNode(retType, retAddr, srcLoad);
}

static void FoldCondBranchToTarget(Compiler* comp, BasicBlock* block, Statement* branchStmt, bool takeTrue)
{
    assert(block->KindIs(BBJ_COND));
    FlowEdge*   keptEdge    = takeTrue ? block->GetTrueEdge() : block->GetFalseEdge();
    FlowEdge*   removedEdge = takeTrue ? block->GetFalseEdge() : block->GetTrueEdge();
    BasicBlock* removedBB   = removedEdge->getDestinationBlock();

    comp->fgRemoveRefPred(removedEdge);
    block->SetKindAndTargetEdge(BBJ_ALWAYS, keptEdge);
    keptEdge->setLikelihood(1.0);

    if (branchStmt != nullptr)
    {
        comp->fgRemoveStmt(block, branchStmt);
    }

    if (removedBB->bbPreds != nullptr)
    {
        for (Statement* stmt : removedBB->Statements())
        {
            if (!stmt->IsPhiDefnStmt())
            {
                break;
            }

            GenTreePhi* phi = stmt->GetRootNode()->Data()->AsPhi();
            for (GenTreePhi::Use** link = &phi->gtUses; *link != nullptr;)
            {
                if ((*link)->GetNode()->AsPhiArg()->gtPredBB == block)
                {
                    *link = (*link)->GetNext();
                }
                else
                {
                    link = &(*link)->NextRef();
                }
            }
        }
    }

    comp->fgModified = true;
}

static bool FoldBreadcrumbToFalse(Compiler* comp, BasicBlock* block, Statement* stmt)
{
    GenTreeAsyncResultAvailable* avail  = nullptr;
    bool                         invert = false;
    if (IsJTrueOfAvailNode(block, stmt, &avail, &invert))
    {
        JITDUMP("Folding unoptimized GT_ASYNC_RESULT_AVAILABLE [%06u] in " FMT_BB " to false\n", comp->dspTreeID(avail),
                block->bbNum);
        FoldCondBranchToTarget(comp, block, stmt, /* takeTrue */ invert);
        return true;
    }

    GenTree** availUse = FindFirstAvailNodeUse(comp, stmt);
    if (availUse != nullptr)
    {
        *availUse = comp->gtNewIconNode(0);
        comp->gtSetStmtInfo(stmt);
        comp->fgSetStmtSeq(stmt);
        comp->fgModified = true;
        return true;
    }

    return false;
}

} // anonymous namespace

bool Compiler::fgIsAsyncAwaitOptCandidate(GenTreeCall* call)
{
    if (!call->IsAsync() || (call->gtCallType != CT_USER_FUNC) || !eeIsIntrinsic(call->gtCallMethHnd))
    {
        return false;
    }

    NamedIntrinsic ni = lookupNamedIntrinsic(call->gtCallMethHnd);
    return (ni == NI_System_Runtime_CompilerServices_AsyncHelpers_Await) ||
           (ni == NI_System_Runtime_CompilerServices_AsyncHelpers_TransparentAwait);
}

Statement* Compiler::fgInsertAsyncResultCheck(BasicBlock** block, Statement* stmt)
{
    auto hasOtherLocalReferences = [this](unsigned lclNum, Statement* first, Statement* second) -> bool {
        auto refersToLocal = [lclNum](GenTree* node) {
            return node->OperIsAnyLocal() && (node->AsLclVarCommon()->GetLclNum() == lclNum);
        };
        for (BasicBlock* b : Blocks())
        {
            for (Statement* s : b->Statements())
            {
                if ((s != first) && (s != second) &&
                    (gtFindNodeInTree<GTF_EMPTY>(s->GetRootNode(), refersToLocal) != nullptr))
                {
                    return true;
                }
            }
        }
        return false;
    };

    GenTree** firstUse = GetAwaitCallUse(stmt);
    if ((firstUse == nullptr) || ((*firstUse)->AsCall()->gtCallType != CT_USER_FUNC))
    {
        return stmt;
    }

    GenTreeCall* firstCall = (*firstUse)->AsCall();
    GenTree**    awaitUse  = firstUse;
    GenTreeCall* awaitCall = firstCall;
    Statement*   awaitStmt = stmt;
    GenTree*     options   = nullptr;

    if (!firstCall->IsAsync())
    {
        if ((firstCall != stmt->GetRootNode()) || !firstCall->IsInlineCandidate() ||
            firstCall->IsGuardedDevirtualizationCandidate() || !varTypeIsStruct(firstCall->gtReturnType) ||
            (firstCall->gtArgs.CountUserArgs() != 2) || !eeIsIntrinsic(firstCall->gtCallMethHnd) ||
            (lookupNamedIntrinsic(firstCall->gtCallMethHnd) != NI_System_Threading_Tasks_Task_ConfigureAwait))
        {
            return stmt;
        }

        CORINFO_SIG_INFO cfgSig;
        info.compCompHnd->getMethodSig(firstCall->gtCallMethHnd, &cfgSig);
        CORINFO_CLASS_HANDLE argCls;
        if ((cfgSig.numArgs != 1) ||
            (strip(info.compCompHnd->getArgType(&cfgSig, cfgSig.args, &argCls)) != CORINFO_TYPE_BOOL))
        {
            return stmt;
        }

        awaitStmt                    = stmt->GetNextStmt();
        GenTreeRetExpr* configResult = firstCall->GetSingleInlineCandidateInfo()->retExpr;
        CallArg*        retBuffer    = firstCall->gtArgs.GetRetBufferArg();
        if ((retBuffer != nullptr) && (awaitStmt != nullptr) && (awaitStmt->GetRootNode() == configResult))
        {
            awaitStmt = awaitStmt->GetNextStmt();
        }
        while ((awaitStmt != nullptr) && awaitStmt->GetRootNode()->IsNothingNode())
        {
            awaitStmt = awaitStmt->GetNextStmt();
        }
        awaitUse = (awaitStmt == nullptr) ? nullptr : GetAwaitCallUse(awaitStmt);
        if (awaitUse == nullptr)
        {
            return stmt;
        }

        awaitCall = (*awaitUse)->AsCall();
        if (awaitCall->gtArgs.CountUserArgs() != 1)
        {
            return stmt;
        }

        GenTree* configured = awaitCall->gtArgs.GetUserArgByIndex(0)->GetNode();
        if (retBuffer == nullptr)
        {
            if (configured != configResult)
            {
                return stmt;
            }
        }
        else
        {
            GenTree* addr = retBuffer->GetNode();
            if (!configured->OperIs(GT_LCL_VAR) || !addr->OperIs(GT_LCL_ADDR) ||
                (addr->AsLclVarCommon()->GetLclOffs() != 0) ||
                (configured->AsLclVar()->GetLclNum() != addr->AsLclVarCommon()->GetLclNum()) ||
                hasOtherLocalReferences(configured->AsLclVar()->GetLclNum(), stmt, awaitStmt))
            {
                return stmt;
            }
        }

        options = firstCall->gtArgs.GetUserArgByIndex(1)->GetNode();
        if (!options->OperIs(GT_LCL_VAR, GT_CNS_INT))
        {
            return stmt;
        }
    }

    if (!fgIsAsyncAwaitOptCandidate(awaitCall) || awaitCall->IsGuardedDevirtualizationCandidate() ||
        awaitCall->GetAsyncInfo().HasResultCheck || (awaitCall->gtArgs.CountUserArgs() != 1))
    {
        return stmt;
    }

    for (CallArg& arg : awaitCall->gtArgs.Args())
    {
        if (!arg.IsUserArg() && ((arg.GetNode()->gtFlags & GTF_ALL_EFFECT) != 0))
        {
            return stmt;
        }
    }

    CallArg*   awaitRetBuffer = awaitCall->gtArgs.GetRetBufferArg();
    Statement* lastSlowStmt   = awaitStmt;
    if (awaitRetBuffer != nullptr)
    {
        GenTree* addr = awaitRetBuffer->GetNode();
        if (!awaitCall->TypeIs(TYP_VOID) || !addr->OperIs(GT_LCL_ADDR) || (addr->AsLclVarCommon()->GetLclOffs() != 0))
        {
            return stmt;
        }
        if (awaitCall->IsInlineCandidate())
        {
            lastSlowStmt = awaitStmt->GetNextStmt();
            if ((lastSlowStmt == nullptr) ||
                (lastSlowStmt->GetRootNode() != awaitCall->GetSingleInlineCandidateInfo()->retExpr))
            {
                return stmt;
            }
        }
    }

    const DebugInfo& debugInfo = awaitStmt->GetDebugInfo();
    if (!impCheckOptimizeAwait(debugInfo.GetLocation().GetOffset()))
    {
        return stmt;
    }

    Statement* firstSlowStmt = stmt;
    CallArg*   taskArg       = firstCall->gtArgs.GetUserArgByIndex(0);
    GenTree*   task          = taskArg->GetNode();
    if ((options != nullptr) && task->OperIs(GT_LCL_ADDR) && (task->AsLclFld()->GetLclOffs() == 0))
    {
        unsigned lclNum = task->AsLclVarCommon()->GetLclNum();
        if (!varTypeIsStruct(lvaGetDesc(lclNum)))
        {
            return stmt;
        }
        task = gtNewLclvNode(lclNum, lvaGetActualType(lclNum));
        if (stmt != (*block)->firstStmt())
        {
            Statement* previous = stmt->GetPrevStmt();
            GenTree*   copy     = previous->GetRootNode();
            if (copy->OperIs(GT_STORE_LCL_VAR) && (copy->AsLclVar()->GetLclNum() == lclNum) &&
                copy->Data()->OperIs(GT_LCL_VAR) && !hasOtherLocalReferences(lclNum, previous, stmt))
            {
                task          = copy->Data();
                firstSlowStmt = previous;
            }
        }
    }
    else if (!task->TypeIs(TYP_REF, TYP_STRUCT))
    {
        return stmt;
    }

    if ((options == nullptr) && varTypeIsStruct(task))
    {
        CORINFO_CLASS_HANDLE taskClass = taskArg->GetSignatureClassHandle();
        const char* className = (taskClass == NO_CLASS_HANDLE) ? nullptr : getClassNameFromMetadata(taskClass, nullptr);
        if ((className == nullptr) ||
            ((strcmp(className, "ValueTask") != 0) && (strcmp(className, "ValueTask`1") != 0)))
        {
            return stmt;
        }
    }

    BasicBlock* guard = *block;
    if (!task->OperIs(GT_LCL_VAR))
    {
        unsigned temp  = lvaGrabTemp(false DEBUGARG("Await operand"));
        GenTree* store = gtNewTempStore(temp, task);
        fgInsertStmtBefore(guard, stmt, gtNewStmt(store, debugInfo));
        taskArg->SetEarlyNode(gtNewLclvNode(temp, lvaGetActualType(temp)));
        task = taskArg->GetNode();
    }

    var_types    retType     = awaitCall->gtReturnType;
    ClassLayout* retLayout   = nullptr;
    GenTree*     retAddrNode = nullptr;
    if (awaitRetBuffer != nullptr)
    {
        retAddrNode = gtCloneExpr(awaitRetBuffer->GetNode());
        retLayout   = typGetObjLayout(awaitCall->gtRetClsHnd);
    }
    else if (retType != TYP_VOID)
    {
        unsigned result = lvaGrabTemp(false DEBUGARG("Await result"));
        if (varTypeIsStruct(retType))
        {
            CORINFO_CLASS_HANDLE retCls = awaitCall->gtRetClsHnd;
            if (retCls == NO_CLASS_HANDLE)
            {
                CORINFO_SIG_INFO awaitSig;
                info.compCompHnd->getMethodSig(awaitCall->gtCallMethHnd, &awaitSig);
                retCls = awaitSig.retTypeClass;
            }
            lvaSetStruct(result, retCls, false);
            retLayout = lvaGetDesc(result)->GetLayout();
        }
        else
        {
            lvaGetDesc(result)->lvType = retType;
        }

        if (awaitCall->IsInlineCandidate())
        {
            InlineCandidateInfo* candidate = awaitCall->GetSingleInlineCandidateInfo();
            GenTreeRetExpr*      original  = candidate->retExpr;
            candidate->retExpr             = gtNewInlineCandidateReturnExpr(awaitCall, original->TypeGet());
            GenTree* store                 = gtNewTempStore(result, candidate->retExpr);
            lastSlowStmt                   = gtNewStmt(store, debugInfo);
            fgInsertStmtAfter(guard, awaitStmt, lastSlowStmt);
            original->gtSubstExpr = gtNewLclvNode(result, lvaGetActualType(result));
            original->gtSubstBB   = nullptr;
        }
        else
        {
            GenTree* store = gtNewTempStore(result, awaitCall);
            lastSlowStmt   = gtNewStmt(store, debugInfo);
            fgInsertStmtBefore(guard, awaitStmt, lastSlowStmt);
            *awaitUse = gtNewLclvNode(result, lvaGetActualType(result));
            gtUpdateStmtSideEffects(awaitStmt);
            if (stmt == awaitStmt)
            {
                stmt          = lastSlowStmt;
                firstSlowStmt = stmt;
            }
        }
        retAddrNode                       = gtNewLclAddrNode(result, 0);
        lvaGetDesc(result)->lvHasLdAddrOp = true;
    }

    awaitCall->GetAsyncInfo().HasResultCheck = true;

    jitstd::vector<GenTree*> ops(getAllocator(CMK_Async));
    GenTree*                 awaitableNode = gtCloneExpr(task);
    ops.push_back(awaitableNode);
    if (options != nullptr)
    {
        ops.push_back(gtCloneExpr(options));
    }
    if (retAddrNode != nullptr)
    {
        ops.push_back(retAddrNode);
    }

    CallArg* resumedDefArg  = awaitCall->gtArgs.FindWellKnownArg(WellKnownArg::AsyncResumedDef);
    bool     hasContextArgs = (resumedDefArg != nullptr);
    if (hasContextArgs)
    {
        ops.push_back(gtCloneExpr(resumedDefArg->GetNode()));
        for (CallArg& arg : awaitCall->gtArgs.Args())
        {
            WellKnownArg wka = arg.GetWellKnownArg();
            if ((wka == WellKnownArg::AsyncResumedUse) || (wka == WellKnownArg::AsyncExecutionContext) ||
                (wka == WellKnownArg::AsyncSynchronizationContext))
            {
                ops.push_back(gtCloneExpr(arg.GetNode()));
            }
        }
    }

    GenTree** opArray = getAllocator(CMK_Async).allocate<GenTree*>(ops.size());
    for (size_t i = 0; i < ops.size(); i++)
    {
        opArray[i] = ops[i];
    }

    AsyncResultAvailableInfo* availInfo = new (this, CMK_Async) AsyncResultAvailableInfo();
    availInfo->AsyncInfo                = new (this, CMK_Async) AsyncCallInfo(awaitCall->GetAsyncInfo());
    availInfo->AwaitMethHnd             = awaitCall->gtCallMethHnd;
    availInfo->RetType                  = retType;
    availInfo->RetLayout                = retLayout;
    availInfo->AwaitableLayout          = varTypeIsStruct(awaitableNode) ? awaitableNode->GetLayout(this) : nullptr;
    availInfo->HasConfigOption          = (options != nullptr);
    availInfo->HasRetAddr               = (retAddrNode != nullptr);
    availInfo->HasContextArgs           = hasContextArgs;

    GenTreeAsyncResultAvailable* availNode =
        new (this, GT_ASYNC_RESULT_AVAILABLE) GenTreeAsyncResultAvailable(opArray, ops.size(), availInfo);
    GenTreeFlags flags = GTF_CALL | GTF_GLOB_REF | GTF_ORDER_SIDEEFF;
    for (GenTree* op : availNode->Operands())
    {
        flags |= op->gtFlags & GTF_ALL_EFFECT;
    }
    availNode->gtFlags |= flags;

    GenTree* test = gtNewOperNode(GT_NE, TYP_INT, availNode, gtNewIconNode(0));
    test->gtFlags |= GTF_RELOP_JMP_USED;

    BasicBlock* slow     = (firstSlowStmt == guard->firstStmt())
                               ? fgSplitBlockAtBeginning(guard)
                               : fgSplitBlockAfterStatement(guard, firstSlowStmt->GetPrevStmt());
    BasicBlock* join     = fgSplitBlockAfterStatement(slow, lastSlowStmt);
    FlowEdge*   slowEdge = guard->GetTargetEdge();
    FlowEdge*   fastEdge = fgAddRefPred(join, guard);
    fastEdge->setLikelihood(0.0);
    guard->SetCond(fastEdge, slowEdge);
    fgInsertStmtAtEnd(guard, gtNewStmt(gtNewOperNode(GT_JTRUE, TYP_VOID, test), debugInfo));

    compHasAsyncResultAvailable = true;
    JITDUMP("Inserted GT_ASYNC_RESULT_AVAILABLE [%06u] in " FMT_BB " (fast -> " FMT_BB ", slow -> " FMT_BB ")\n",
            dspTreeID(availNode), guard->bbNum, join->bbNum, slow->bbNum);

    *block = slow;
    return stmt;
}

class AsyncAwaitOptimizer
{
    static constexpr unsigned MaxVisitedBlocks = 64;
    static constexpr unsigned MaxSsaChain      = 32;

    struct SsaVar
    {
        unsigned LclNum = BAD_VAR_NUM;
        unsigned SsaNum = SsaConfig::FIRST_SSA_NUM;

        bool operator==(const SsaVar& other) const
        {
            return (LclNum == other.LclNum) && (SsaNum == other.SsaNum);
        }
    };

    struct DefSite
    {
        BasicBlock*           Block = nullptr;
        Statement*            Stmt  = nullptr;
        GenTreeCall*          Call  = nullptr;
        SsaVar                Var;
        CORINFO_METHOD_HANDLE AsyncVariantHnd = NO_METHOD_HANDLE;
        CORINFO_SIG_INFO      AsyncVariantSig = {};
        bool                  IsConvertible   = false;
        bool                  IsCovariantVoid = false;
    };

    struct BreadcrumbSite
    {
        BasicBlock*                  Block     = nullptr;
        Statement*                   Stmt      = nullptr;
        GenTreeAsyncResultAvailable* AvailNode = nullptr;
        GenTree**                    NodeUse   = nullptr;
        bool                         IsJTrue   = false;
        bool                         Invert    = false;
    };

    Compiler* m_compiler;
    bool      m_needsSsaRebuild = false;

public:
    explicit AsyncAwaitOptimizer(Compiler* compiler)
        : m_compiler(compiler)
    {
    }

    bool Run()
    {
        jitstd::vector<BreadcrumbSite> sites(m_compiler->getAllocator(CMK_Async));
        for (BasicBlock* block : m_compiler->Blocks())
        {
            for (Statement* stmt : block->Statements())
            {
                if ((stmt->GetRootNode()->gtFlags & GTF_CALL) == 0)
                {
                    continue;
                }

                BreadcrumbSite site;
                site.Block = block;
                site.Stmt  = stmt;
                if (IsJTrueOfAvailNode(block, stmt, &site.AvailNode, &site.Invert))
                {
                    site.IsJTrue = true;
                    sites.push_back(site);
                }
                else if (GenTree** availUse = FindFirstAvailNodeUse(m_compiler, stmt))
                {
                    site.AvailNode = (*availUse)->AsAsyncResultAvailable();
                    site.NodeUse   = availUse;
                    sites.push_back(site);
                }
            }
        }

        bool anyChanged = false;
        for (const BreadcrumbSite& site : sites)
        {
            anyChanged |= ProcessSite(site);
        }

        if (m_needsSsaRebuild)
        {
            m_compiler->optAsyncAwaitNeedsSsaRebuild = true;
            m_compiler->fgSsaValid                   = false;
        }

        return anyChanged;
    }

private:
    void MorphAndOrderStmt(BasicBlock* block, Statement* stmt)
    {
        m_compiler->compCurBB   = block;
        m_compiler->fgMorphStmt = stmt;
        stmt->SetRootNode(m_compiler->fgMorphTree(stmt->GetRootNode()));
        m_compiler->gtSetStmtInfo(stmt);
        m_compiler->fgSetStmtSeq(stmt);
    }

    bool ResolveContextHandling(GenTreeAsyncResultAvailable* avail, ContinuationContextHandling* outHandling)
    {
        if (avail->HasConfigOption())
        {
            int val = -1;
            if (!TryGetConstantInt(m_compiler, avail->GetConfigOption(), &val) || ((val != 0) && (val != 1)))
            {
                return false;
            }
            *outHandling = (val == 0) ? ContinuationContextHandling::ContinueOnThreadPool
                                      : ContinuationContextHandling::ContinueOnCapturedContext;
            return true;
        }

        const bool isTransparent = m_compiler->eeIsIntrinsic(avail->GetAwaitMethHnd()) &&
                                   (m_compiler->lookupNamedIntrinsic(avail->GetAwaitMethHnd()) ==
                                    NI_System_Runtime_CompilerServices_AsyncHelpers_TransparentAwait);
        *outHandling = isTransparent ? avail->GetAsyncInfo().ContinuationContextHandling
                                     : ContinuationContextHandling::ContinueOnCapturedContext;
        return true;
    }

    Statement* FindDefStatementInBlock(BasicBlock* block, SsaVar var, GenTree* defNode)
    {
        for (Statement* stmt : block->Statements())
        {
            GenTree* root = stmt->GetRootNode();
            if (defNode != nullptr)
            {
                if ((root == defNode) || (root->OperIs(GT_STORE_LCL_VAR) && (root->Data() == defNode)))
                {
                    return stmt;
                }
            }
            else if (root->IsCall() && root->AsCall()->gtArgs.HasRetBuffer())
            {
                GenTree* retBuf = root->AsCall()->gtArgs.GetRetBufferArg()->GetNode();
                if (retBuf->OperIs(GT_LCL_ADDR) && (retBuf->AsLclVarCommon()->GetLclNum() == var.LclNum) &&
                    (retBuf->AsLclVarCommon()->GetSsaNum() == var.SsaNum))
                {
                    return stmt;
                }
            }
        }
        return nullptr;
    }

    bool TryClassifyCallDef(GenTreeCall* origCall, GenTreeAsyncResultAvailable* avail, DefSite* outDef)
    {
        if (origCall->IsAsync() || (origCall->gtCallType != CT_USER_FUNC) || origCall->IsTailPrefixedCall() ||
            (origCall->IsVirtual() && !origCall->IsVirtualVtable()))
        {
            return false;
        }

        bool                  variantIsThunk = false;
        CORINFO_METHOD_HANDLE asyncVariant =
            m_compiler->info.compCompHnd->getAsyncOtherVariant(origCall->gtCallMethHnd, &variantIsThunk);
        if ((asyncVariant == NO_METHOD_HANDLE) || (!origCall->IsVirtual() && variantIsThunk))
        {
            return false;
        }

        CORINFO_SIG_INFO origSig;
        CORINFO_SIG_INFO asyncSig;
        m_compiler->info.compCompHnd->getMethodSig(origCall->gtCallMethHnd, &origSig);
        m_compiler->info.compCompHnd->getMethodSig(asyncVariant, &asyncSig);
        if (!asyncSig.isAsyncCall() || (origSig.hasTypeArg() != asyncSig.hasTypeArg()))
        {
            return false;
        }

        if (asyncSig.hasTypeArg())
        {
            if (origCall->IsVirtual())
            {
                return false;
            }
            if (asyncSig.sigInst.methInstCount > 0)
            {
                CallArg* instArg = origCall->gtArgs.FindWellKnownArg(WellKnownArg::InstParam);
                if (m_compiler->IsAot() || (instArg == nullptr) ||
                    !instArg->GetNode()->IsIconHandle(GTF_ICON_METHOD_HDL))
                {
                    return false;
                }
            }
        }

        var_types            awaitRetType = avail->GetRetType();
        var_types            asyncRetType = JITtype2varType(asyncSig.retType);
        CORINFO_CLASS_HANDLE awaitRetCls =
            (avail->GetRetLayout() != nullptr) ? avail->GetRetLayout()->GetClassHandle() : NO_CLASS_HANDLE;

        if (awaitRetType == TYP_VOID)
        {
            outDef->IsCovariantVoid = (asyncRetType != TYP_VOID);
        }
        else if ((asyncRetType != awaitRetType) ||
                 (varTypeIsStruct(awaitRetType) && (asyncSig.retTypeClass != awaitRetCls)))
        {
            return false;
        }

        outDef->IsConvertible   = true;
        outDef->Call            = origCall;
        outDef->AsyncVariantHnd = asyncVariant;
        outDef->AsyncVariantSig = asyncSig;
        return true;
    }

    bool CollectSsaDefs(SsaVar                       rootVar,
                        GenTreeAsyncResultAvailable* avail,
                        jitstd::vector<SsaVar>&      chainVars,
                        jitstd::vector<DefSite>&     defSites)
    {
        ArrayStack<SsaVar> worklist(m_compiler->getAllocator(CMK_Async));
        worklist.Push(rootVar);
        chainVars.push_back(rootVar);

        auto pushNext = [&](SsaVar next) -> bool {
            if (Contains(chainVars, next) || (chainVars.size() >= MaxSsaChain))
            {
                return false;
            }
            chainVars.push_back(next);
            worklist.Push(next);
            return true;
        };

        while (!worklist.Empty())
        {
            SsaVar     cur = worklist.Pop();
            LclVarDsc* dsc = m_compiler->lvaGetDesc(cur.LclNum);
            if (!m_compiler->lvaInSsa(cur.LclNum) || !dsc->lvPerSsaData.IsValidSsaNum(cur.SsaNum) ||
                dsc->IsAddressExposed() || dsc->lvPinned)
            {
                return false;
            }

            LclSsaVarDsc* ssaData  = dsc->GetPerSsaData(cur.SsaNum);
            BasicBlock*   defBlock = ssaData->GetBlock();
            GenTree*      defNode  = ssaData->GetDefNode();
            if (defBlock == nullptr)
            {
                DefSite fb;
                fb.Var = cur;
                defSites.push_back(fb);
                continue;
            }

            if ((defNode != nullptr) && defNode->OperIs(GT_STORE_LCL_VAR))
            {
                if (defNode->Data()->OperIs(GT_PHI))
                {
                    for (GenTreePhi::Use& use : defNode->Data()->AsPhi()->Uses())
                    {
                        GenTreePhiArg* arg = use.GetNode()->AsPhiArg();
                        if (!pushNext({arg->GetLclNum(), arg->GetSsaNum()}))
                        {
                            return false;
                        }
                    }
                    continue;
                }

                if (defNode->Data()->OperIs(GT_LCL_VAR) &&
                    (defNode->Data()->AsLclVarCommon()->GetSsaNum() != SsaConfig::RESERVED_SSA_NUM))
                {
                    if (!pushNext({defNode->Data()->AsLclVarCommon()->GetLclNum(),
                                   defNode->Data()->AsLclVarCommon()->GetSsaNum()}))
                    {
                        return false;
                    }
                    continue;
                }
            }

            DefSite def;
            def.Var   = cur;
            def.Block = defBlock;
            def.Stmt  = FindDefStatementInBlock(defBlock, cur, defNode);
            if (def.Stmt != nullptr)
            {
                GenTree*     root = def.Stmt->GetRootNode();
                GenTreeCall* call = root->IsCall() ? root->AsCall()
                                                   : ((root->OperIs(GT_STORE_LCL_VAR) && root->Data()->IsCall())
                                                          ? root->Data()->AsCall()
                                                          : nullptr);
                if (call != nullptr)
                {
                    TryClassifyCallDef(call, avail, &def);
                }
            }

            defSites.push_back(def);
        }

        return !defSites.empty();
    }

    bool IsPureInterveningStmt(BasicBlock* block, Statement* stmt)
    {
        GenTree* root = stmt->GetRootNode();
        if (IsNopTree(root) || stmt->IsPhiDefnStmt())
        {
            return true;
        }

        if ((root->gtFlags & (GTF_CALL | GTF_EXCEPT | GTF_ORDER_SIDEEFF | GTF_GLOB_REF)) != 0)
        {
            return false;
        }

        if ((root->gtFlags & GTF_ASG) != 0)
        {
            if (m_compiler->ehIsInsideNonAsyncContextRestoreRegion(block))
            {
                return false;
            }

            bool hasBadAsg = false;
            auto checkAsg  = [this, &hasBadAsg](GenTree* node) -> bool {
                if ((node->gtFlags & GTF_ASG) == 0)
                {
                    return false;
                }
                if (node->OperIs(GT_STORE_LCL_VAR, GT_STORE_LCL_FLD))
                {
                    if (m_compiler->lvaGetDesc(node->AsLclVarCommon()->GetLclNum())->IsAddressExposed())
                    {
                        hasBadAsg = true;
                        return true;
                    }
                    return false;
                }
                if (!node->OperIs(GT_COMMA))
                {
                    hasBadAsg = true;
                    return true;
                }
                return false;
            };
            m_compiler->gtFindNodeInTree<GTF_ASG>(root, checkAsg);
            return !hasBadAsg;
        }

        return true;
    }

    bool VerifyPathsAndUses(const BreadcrumbSite&          site,
                            const jitstd::vector<DefSite>& defSites,
                            const jitstd::vector<SsaVar>&  chainVars)
    {
        jitstd::vector<BasicBlock*> visited(m_compiler->getAllocator(CMK_Async));
        ArrayStack<BasicBlock*>     worklist(m_compiler->getAllocator(CMK_Async));
        bool                        anyPredDef = false;

        auto enqueueSuccs = [&](BasicBlock* b) -> bool {
            if (b->NumSucc() == 0)
            {
                return false;
            }
            for (BasicBlock* succ : b->Succs())
            {
                if ((succ != site.Block) && !Contains(visited, succ))
                {
                    if (visited.size() >= MaxVisitedBlocks)
                    {
                        return false;
                    }
                    visited.push_back(succ);
                    worklist.Push(succ);
                }
            }
            return true;
        };

        for (const DefSite& def : defSites)
        {
            if (!def.IsConvertible)
            {
                continue;
            }
            if ((def.Block->bbTryIndex != site.Block->bbTryIndex) || (def.Block->bbHndIndex != site.Block->bbHndIndex))
            {
                return false;
            }

            for (Statement* s                                                          = def.Stmt->GetNextStmt();
                 (s != nullptr) && !((def.Block == site.Block) && (s == site.Stmt)); s = s->GetNextStmt())
            {
                if (!IsPureInterveningStmt(def.Block, s))
                {
                    return false;
                }
            }

            if (def.Block != site.Block)
            {
                anyPredDef = true;
                if (!enqueueSuccs(def.Block))
                {
                    return false;
                }
            }
        }

        while (!worklist.Empty())
        {
            BasicBlock* b = worklist.Pop();
            if ((b->bbTryIndex != site.Block->bbTryIndex) || (b->bbHndIndex != site.Block->bbHndIndex))
            {
                return false;
            }
            for (Statement* s : b->Statements())
            {
                if (!IsPureInterveningStmt(b, s))
                {
                    return false;
                }
            }
            if (!enqueueSuccs(b))
            {
                return false;
            }
        }

        if (anyPredDef)
        {
            for (Statement* s = site.Block->firstStmt(); (s != nullptr) && (s != site.Stmt); s = s->GetNextStmt())
            {
                if (!IsPureInterveningStmt(site.Block, s))
                {
                    return false;
                }
            }
        }

        jitstd::vector<SsaVar> checkedVars(m_compiler->getAllocator(CMK_Async));
        for (const SsaVar& v : chainVars)
        {
            bool isFallback = false;
            for (const DefSite& def : defSites)
            {
                if (!def.IsConvertible && (def.Var == v))
                {
                    isFallback = true;
                    break;
                }
            }
            if (!isFallback)
            {
                checkedVars.push_back(v);
            }
        }

        BasicBlock* falseTarget =
            site.IsJTrue ? (site.Invert ? site.Block->GetTrueTarget() : site.Block->GetFalseTarget()) : nullptr;

        for (BasicBlock* block : m_compiler->Blocks())
        {
            if ((falseTarget != nullptr) && (falseTarget->bbRefs == 1) &&
                ((block == falseTarget) ||
                 ((m_compiler->m_domTree != nullptr) && m_compiler->m_domTree->Dominates(falseTarget, block))))
            {
                continue;
            }

            for (Statement* stmt : block->Statements())
            {
                if (stmt == site.Stmt)
                {
                    continue;
                }

                GenTree* root = stmt->GetRootNode();
                if (root->OperIs(GT_STORE_LCL_VAR) &&
                    Contains(checkedVars,
                             SsaVar{root->AsLclVarCommon()->GetLclNum(), root->AsLclVarCommon()->GetSsaNum()}))
                {
                    continue;
                }

                bool foundBadUse = false;
                auto checkUse    = [&](GenTree* node) -> bool {
                    if (!node->OperIs(GT_LCL_VAR, GT_LCL_FLD, GT_PHI_ARG))
                    {
                        return false;
                    }
                    if (!Contains(checkedVars,
                                     SsaVar{node->AsLclVarCommon()->GetLclNum(), node->AsLclVarCommon()->GetSsaNum()}))
                    {
                        return false;
                    }
                    foundBadUse = true;
                    return true;
                };
                m_compiler->gtFindNodeInTree<GTF_EMPTY>(root, checkUse);
                if (foundBadUse)
                {
                    return false;
                }
            }
        }

        return true;
    }

    void RewriteCallDefToAsyncVariant(DefSite&                     def,
                                      GenTreeAsyncResultAvailable* avail,
                                      ContinuationContextHandling  targetContextHandling,
                                      unsigned                     resultLcl)
    {
        GenTreeCall* origCall   = def.Call;
        var_types    newRetType = JITtype2varType(def.AsyncVariantSig.retType);
        GenTreeCall* newCall =
            m_compiler->gtNewUserCallNode(def.AsyncVariantHnd,
                                          (newRetType == TYP_VOID) ? TYP_VOID : genActualType(newRetType));
        newCall->gtReturnType    = newRetType;
        newCall->gtInlineContext = origCall->gtInlineContext;
        newCall->gtFlags |= origCall->gtFlags & (GTF_CALL_NULLCHECK | GTF_CALL_VIRT_VTABLE);
        if (origCall->IsVirtualVtable())
        {
            newCall->gtCallMoreFlags |= GTF_CALL_M_EXPANDED_EARLY;
        }

#if defined(DEBUG) || defined(TARGET_WASMARCH)
        newCall->callSig = new (m_compiler,
#ifdef TARGET_WASMARCH
                                CMK_ASTNode
#else
                                CMK_DebugOnly
#endif
                                ) CORINFO_SIG_INFO(def.AsyncVariantSig);
#endif

        for (CallArg& arg : origCall->gtArgs.Args())
        {
            if (arg.IsArgAddedLate() || (arg.GetWellKnownArg() == WellKnownArg::RetBuffer))
            {
                continue;
            }

            GenTree* argNode = ((arg.GetEarlyNode() != nullptr) && (arg.GetLateNode() != nullptr) &&
                                (arg.GetEarlyNode() != arg.GetLateNode()))
                                   ? m_compiler->gtNewOperNode(GT_COMMA, arg.GetLateNode()->TypeGet(),
                                                               arg.GetEarlyNode(), arg.GetLateNode())
                                   : arg.GetNode();

            if ((arg.GetWellKnownArg() == WellKnownArg::InstParam) && def.AsyncVariantSig.hasTypeArg() &&
                (def.AsyncVariantSig.sigInst.methInstCount > 0))
            {
                argNode = m_compiler->gtNewIconHandleNode((size_t)def.AsyncVariantHnd, GTF_ICON_METHOD_HDL);
            }

            NewCallArg copiedArg = varTypeIsStruct(arg.GetSignatureType())
                                       ? NewCallArg::Struct(argNode, arg.GetSignatureType(), arg.GetSignatureLayout())
                                       : NewCallArg::Primitive(argNode, arg.GetSignatureType());
            copiedArg.WellKnown(arg.GetWellKnownArg());
            newCall->gtArgs.PushBack(m_compiler, copiedArg);
            newCall->gtFlags |= argNode->gtFlags & GTF_ALL_EFFECT;
        }

        NewCallArg asyncContArg =
            NewCallArg::Primitive(m_compiler->gtNewNull(), TYP_REF).WellKnown(WellKnownArg::AsyncContinuation);
        if (Target::g_tgtArgOrder == Target::ARG_ORDER_R2L)
        {
            CallArg* afterArg = newCall->gtArgs.FindWellKnownArg(WellKnownArg::InstParam);
            if (afterArg == nullptr)
            {
                afterArg = newCall->gtArgs.GetThisArg();
            }
            if (afterArg != nullptr)
            {
                newCall->gtArgs.InsertAfter(m_compiler, afterArg, asyncContArg);
            }
            else
            {
                newCall->gtArgs.PushFront(m_compiler, asyncContArg);
            }
        }
        else
        {
            newCall->gtArgs.PushBack(m_compiler, asyncContArg);
        }

        if (avail->HasContextArgs())
        {
            auto pushCtx = [&](GenTree* node, WellKnownArg wka) {
                GenTree* cloned = m_compiler->gtCloneExpr(node);
                if (wka == WellKnownArg::AsyncResumedDef)
                {
                    cloned->gtFlags &= ~(GTF_VAR_DEF | GTF_VAR_USEASG);
                }
                newCall->gtArgs.PushBack(m_compiler, NewCallArg::Primitive(cloned).WellKnown(wka));
                newCall->gtFlags |= cloned->gtFlags & GTF_ALL_EFFECT;
            };

            pushCtx(avail->GetAsyncResumedDef(), WellKnownArg::AsyncResumedDef);
            for (size_t i = 0; i < avail->GetContextFrameCount(); i++)
            {
                pushCtx(avail->GetContextFrameArg(i, 0), WellKnownArg::AsyncResumedUse);
                pushCtx(avail->GetContextFrameArg(i, 1), WellKnownArg::AsyncExecutionContext);
                pushCtx(avail->GetContextFrameArg(i, 2), WellKnownArg::AsyncSynchronizationContext);
            }
        }

        AsyncCallInfo* asyncInfo               = new (m_compiler, CMK_Async) AsyncCallInfo();
        asyncInfo->CallAsyncDebugInfo          = avail->GetAsyncInfo().CallAsyncDebugInfo;
        asyncInfo->ContinuationContextHandling = targetContextHandling;
        asyncInfo->InlineFrameContextHandling  = avail->GetAsyncInfo().InlineFrameContextHandling;

        CallArg* resumedDef = newCall->gtArgs.FindWellKnownArg(WellKnownArg::AsyncResumedDef);
        if ((resumedDef != nullptr) && resumedDef->GetNode()->OperIs(GT_LCL_ADDR))
        {
            asyncInfo->DefinesResumedIndicator = true;
            resumedDef->GetNode()->gtFlags |= GTF_VAR_DEF;
            newCall->gtFlags |= GTF_ASG;
        }

        if (avail->GetAsyncInfo().IsTailAwait && !def.IsCovariantVoid &&
            (newCall->gtReturnType == m_compiler->info.compRetType))
        {
            CORINFO_METHOD_HANDLE exactCalleeHnd = newCall->IsVirtual() ? nullptr : def.AsyncVariantHnd;
            asyncInfo->IsTailAwait =
                m_compiler->info.compCompHnd->canTailCall(m_compiler->info.compMethodHnd, def.AsyncVariantHnd,
                                                          exactCalleeHnd, /* fIsTailPrefix */ false);
        }

        newCall->SetIsAsync(asyncInfo);

        unsigned dstLcl  = def.IsCovariantVoid ? BAD_VAR_NUM : resultLcl;
        GenTree* newRoot = newCall;
        if (varTypeIsStruct(newRetType))
        {
            newCall->gtRetClsHnd = def.AsyncVariantSig.retTypeClass;
            var_types simdRet    = m_compiler->impNormStructType(newCall->gtRetClsHnd);
            if (simdRet != newCall->TypeGet())
            {
                newCall->ChangeType(simdRet);
            }

#if FEATURE_MULTIREG_RET
            newCall->InitializeStructReturnType(m_compiler, newCall->gtRetClsHnd, newCall->GetUnmanagedCallConv());
#endif

            Compiler::structPassingKind howToReturnStruct;
            m_compiler->getReturnTypeForStruct(newCall->gtRetClsHnd, newCall->GetUnmanagedCallConv(),
                                               &howToReturnStruct);
            if (howToReturnStruct == Compiler::SPK_ByReference)
            {
                newCall->gtCallMoreFlags |= GTF_CALL_M_RETBUFFARG | GTF_CALL_M_RETBUFFARG_LCLOPT;
                unsigned retBufLcl = dstLcl;
                if (retBufLcl == BAD_VAR_NUM)
                {
                    retBufLcl = m_compiler->lvaGrabTemp(true DEBUGARG("Discarded covariant async struct result"));
                    m_compiler->lvaSetStruct(retBufLcl, newCall->gtRetClsHnd, false);
                }

                GenTree* retBufAddr = m_compiler->gtNewLclAddrNode(retBufLcl, 0);
                retBufAddr->gtFlags |= GTF_VAR_DEF;
                INDEBUG(m_compiler->lvaGetDesc(retBufLcl)->SetDefinedViaAddress(true));
                m_compiler->lvaSetHiddenBufferStructArg(retBufLcl);
                newCall->gtFlags |= GTF_ASG;

                NewCallArg retBufArg = NewCallArg::Primitive(retBufAddr).WellKnown(WellKnownArg::RetBuffer);
                CallArg*   thisArg   = newCall->gtArgs.GetThisArg();
                if (thisArg != nullptr)
                {
                    newCall->gtArgs.InsertAfter(m_compiler, thisArg, retBufArg);
                }
                else
                {
                    newCall->gtArgs.PushFront(m_compiler, retBufArg);
                }
                newCall->gtType = TYP_VOID;
                newRoot         = newCall;
            }
            else if (dstLcl != BAD_VAR_NUM)
            {
                newRoot = m_compiler->gtNewStoreLclVarNode(dstLcl, newCall);
            }
        }
        else if (dstLcl != BAD_VAR_NUM)
        {
            newRoot = m_compiler->gtNewStoreLclVarNode(dstLcl, newCall);
        }

        def.Stmt->SetRootNode(newRoot);
        MorphAndOrderStmt(def.Block, def.Stmt);

        JITDUMP("  Rewrote def in " FMT_BB " to direct runtime-async call [%06u] (%s)\n", def.Block->bbNum,
                m_compiler->dspTreeID(newCall), m_compiler->eeGetMethodFullName(def.AsyncVariantHnd));
    }

    bool CanRedirectDirectly(const BreadcrumbSite&          site,
                             const jitstd::vector<DefSite>& defSites,
                             const jitstd::vector<SsaVar>&  chainVars)
    {
        if (!site.IsJTrue)
        {
            return false;
        }

        for (Statement* s = site.Block->firstStmt(); (s != nullptr) && (s != site.Stmt); s = s->GetNextStmt())
        {
            GenTree* root = s->GetRootNode();
            if (IsNopTree(root) || s->IsPhiDefnStmt())
            {
                continue;
            }
            if (root->OperIs(GT_STORE_LCL_VAR) &&
                Contains(chainVars, SsaVar{root->AsLclVarCommon()->GetLclNum(), root->AsLclVarCommon()->GetSsaNum()}))
            {
                continue;
            }
            return false;
        }

        for (const DefSite& def : defSites)
        {
            if (def.IsConvertible &&
                ((def.Block == site.Block) || !def.Block->KindIs(BBJ_ALWAYS) || !def.Block->TargetIs(site.Block)))
            {
                return false;
            }
        }

        return true;
    }

    bool ProcessSite(const BreadcrumbSite& site)
    {
        auto bailOut = [&]() -> bool {
            if (FoldBreadcrumbToFalse(m_compiler, site.Block, site.Stmt))
            {
                m_needsSsaRebuild = true;
                return true;
            }
            return false;
        };

        GenTreeAsyncResultAvailable* avail     = site.AvailNode;
        GenTree*                     awaitable = avail->GetAwaitable();
        if (!awaitable->OperIs(GT_LCL_VAR) || (awaitable->AsLclVarCommon()->GetSsaNum() == SsaConfig::RESERVED_SSA_NUM))
        {
            return bailOut();
        }

        ContinuationContextHandling targetHandling = ContinuationContextHandling::ContinueOnCapturedContext;
        if (!ResolveContextHandling(avail, &targetHandling))
        {
            return bailOut();
        }

        SsaVar targetVar{awaitable->AsLclVarCommon()->GetLclNum(), awaitable->AsLclVarCommon()->GetSsaNum()};
        jitstd::vector<SsaVar>  chainVars(m_compiler->getAllocator(CMK_Async));
        jitstd::vector<DefSite> defSites(m_compiler->getAllocator(CMK_Async));
        if (!CollectSsaDefs(targetVar, avail, chainVars, defSites))
        {
            return bailOut();
        }

        unsigned numOptimized = 0;
        unsigned numFallback  = 0;
        for (const DefSite& def : defSites)
        {
            (def.IsConvertible ? numOptimized : numFallback)++;
        }

        if ((numOptimized == 0) || !VerifyPathsAndUses(site, defSites, chainVars))
        {
            return bailOut();
        }

        const bool canRedirectDirectly = CanRedirectDirectly(site, defSites, chainVars);
        if ((numFallback > 0) && !canRedirectDirectly)
        {
            return bailOut();
        }

        JITDUMP("Optimizing GT_ASYNC_RESULT_AVAILABLE [%06u] in " FMT_BB " (%u optimized, %u fallback%s)\n",
                m_compiler->dspTreeID(avail), site.Block->bbNum, numOptimized, numFallback,
                canRedirectDirectly ? ", direct redirect" : "");

        var_types    retType   = avail->GetRetType();
        ClassLayout* retLayout = avail->GetRetLayout();
        GenTree*     retAddr   = avail->HasRetAddr() ? avail->GetRetAddr() : nullptr;

        unsigned resultLcl     = BAD_VAR_NUM;
        bool     storeDirectly = false;
        if (retType != TYP_VOID)
        {
            if ((retAddr != nullptr) && retAddr->OperIs(GT_LCL_ADDR) && (retAddr->AsLclFld()->GetLclOffs() == 0))
            {
                resultLcl     = retAddr->AsLclVarCommon()->GetLclNum();
                storeDirectly = true;
            }
            else
            {
                resultLcl = m_compiler->lvaGrabTemp(true DEBUGARG("Pushed await result"));
                if (varTypeIsStruct(retType))
                {
                    m_compiler->lvaSetStruct(resultLcl, retLayout->GetClassHandle(), false);
                }
                else
                {
                    m_compiler->lvaGetDesc(resultLcl)->lvType = retType;
                }
            }
        }

        BasicBlock* trueTarget =
            site.IsJTrue ? (site.Invert ? site.Block->GetFalseTarget() : site.Block->GetTrueTarget()) : nullptr;

        for (DefSite& def : defSites)
        {
            if (!def.IsConvertible)
            {
                continue;
            }

            RewriteCallDefToAsyncVariant(def, avail, targetHandling, resultLcl);

            if (canRedirectDirectly)
            {
                if ((retAddr != nullptr) && !storeDirectly)
                {
                    GenTree* store =
                        BuildRetAddrStore(m_compiler, m_compiler->gtCloneExpr(retAddr), retType, retLayout, resultLcl);
                    Statement* storeStmt = m_compiler->gtNewStmt(store, def.Stmt->GetDebugInfo());
                    m_compiler->fgInsertStmtAfter(def.Block, def.Stmt, storeStmt);
                    MorphAndOrderStmt(def.Block, storeStmt);
                }

                m_compiler->fgRedirectEdge(def.Block->TargetEdgeRef(), trueTarget);
                m_compiler->fgPgoConsistent = false;
                JITDUMP("  Redirected " FMT_BB " directly to " FMT_BB "\n", def.Block->bbNum, trueTarget->bbNum);
            }
        }

        if (canRedirectDirectly)
        {
            FoldCondBranchToTarget(m_compiler, site.Block, site.Stmt, /* takeTrue */ site.Invert);
        }
        else if (site.IsJTrue)
        {
            if ((retAddr != nullptr) && !storeDirectly)
            {
                GenTree*   store     = BuildRetAddrStore(m_compiler, retAddr, retType, retLayout, resultLcl);
                Statement* storeStmt = m_compiler->gtNewStmt(store, site.Stmt->GetDebugInfo());
                m_compiler->fgInsertStmtBefore(site.Block, site.Stmt, storeStmt);
                MorphAndOrderStmt(site.Block, storeStmt);
            }
            FoldCondBranchToTarget(m_compiler, site.Block, site.Stmt, /* takeTrue */ !site.Invert);
        }
        else
        {
            GenTree* replacement = m_compiler->gtNewIconNode(1);
            if ((retAddr != nullptr) && !storeDirectly)
            {
                GenTree* store = BuildRetAddrStore(m_compiler, retAddr, retType, retLayout, resultLcl);
                replacement    = m_compiler->gtNewOperNode(GT_COMMA, TYP_INT, store, replacement);
            }
            *site.NodeUse = replacement;
            MorphAndOrderStmt(site.Block, site.Stmt);
        }

        m_compiler->fgModified = true;
        m_needsSsaRebuild      = true;
        return true;
    }
};

PhaseStatus Compiler::fgOptimizeAsyncAwaits()
{
    assert(compIsAsync());
    optAsyncAwaitNeedsSsaRebuild = false;

    AsyncAwaitOptimizer optimizer(this);
    bool                changed = optimizer.Run();
    compHasAsyncResultAvailable = false;

    if (optAsyncAwaitNeedsSsaRebuild)
    {
        fgInvalidateDfsTree();
        fgDfsBlocksAndRemove();
        m_domTree = FlowGraphDominatorTree::Build(m_dfsTree);
        m_loops   = FlowGraphNaturalLoops::Find(m_dfsTree);
    }

    return changed ? PhaseStatus::MODIFIED_EVERYTHING : PhaseStatus::MODIFIED_NOTHING;
}

void Compiler::fgCleanupAsyncResultAvailable()
{
    for (BasicBlock* block : Blocks())
    {
        for (Statement* stmt = block->firstStmt(); stmt != nullptr;)
        {
            Statement* nextStmt = stmt->GetNextStmt();
            if ((stmt->GetRootNode()->gtFlags & GTF_CALL) != 0)
            {
                FoldBreadcrumbToFalse(this, block, stmt);
            }
            stmt = nextStmt;
        }
    }
    compHasAsyncResultAvailable = false;
}
