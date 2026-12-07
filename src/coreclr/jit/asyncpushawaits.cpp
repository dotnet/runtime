// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "jitpch.h"

class AsyncPushAwaits
{
    static constexpr unsigned MaxVisitedBlocks = 64;

    struct DefSite
    {
        BasicBlock*           Block           = nullptr;
        Statement*            Stmt            = nullptr;
        GenTreeCall*          Call            = nullptr;
        CORINFO_METHOD_HANDLE AsyncVariantHnd = NO_METHOD_HANDLE;
        CORINFO_SIG_INFO      AsyncVariantSig = {};
        bool                  IsConvertible   = false;
        bool                  IsCovariantVoid = false;
    };

    Compiler* m_compiler;

public:
    explicit AsyncPushAwaits(Compiler* compiler)
        : m_compiler(compiler)
    {
    }

    bool InsertChecks()
    {
        bool changed = false;
        for (BasicBlock* block = m_compiler->fgFirstBB; block != nullptr; block = block->Next())
        {
            for (Statement* stmt = block->firstStmt(); stmt != nullptr;)
            {
                Statement* nextStmt = stmt->GetNextStmt();
                if ((stmt->GetRootNode()->gtFlags & GTF_CALL) != 0)
                {
                    BasicBlock* join = InsertCheck(block, stmt);
                    if (join != nullptr)
                    {
                        changed = true;
                        block   = join;
                        stmt    = block->firstStmt();
                        continue;
                    }
                }
                stmt = nextStmt;
            }
        }
        return changed;
    }

    bool Run()
    {
        struct Visitor final : public GenTreeVisitor<Visitor>
        {
            AsyncPushAwaits* Owner;
            BasicBlock*      Block   = nullptr;
            Statement*       Stmt    = nullptr;
            bool             Changed = false;

            enum
            {
                DoPreOrder = true,
            };

            explicit Visitor(AsyncPushAwaits* owner)
                : GenTreeVisitor(owner->m_compiler)
                , Owner(owner)
            {
            }

            Compiler::fgWalkResult PreOrderVisit(GenTree** use, GenTree* user)
            {
                if ((*use)->IsCall() && (*use)->AsCall()->IsHelperCall(JIT_HELP_ASYNC_RESULT_AVAILABLE))
                {
                    bool removedBranch = false;
                    Changed |= Owner->ProcessCheck(Block, Stmt, (*use)->AsCall(), &removedBranch);
                    if (removedBranch)
                    {
                        RemovedBranch = true;
                        return Compiler::WALK_ABORT;
                    }
                    return Compiler::WALK_SKIP_SUBTREES;
                }
                return Compiler::WALK_CONTINUE;
            }

            bool RemovedBranch = false;
        };

        Visitor visitor(this);
        for (BasicBlock* block : m_compiler->Blocks())
        {
            visitor.Block = block;
            for (Statement* stmt = block->firstStmt(); stmt != nullptr;)
            {
                Statement* nextStmt   = stmt->GetNextStmt();
                visitor.RemovedBranch = false;
                if ((stmt->GetRootNode()->gtFlags & GTF_CALL) != 0)
                {
                    visitor.Stmt = stmt;
                    visitor.WalkTree(stmt->GetRootNodePointer(), nullptr);
                }
                if (visitor.RemovedBranch)
                {
                    break;
                }
                stmt = nextStmt;
            }
        }

        return visitor.Changed;
    }

private:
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

    static Statement* GetPrevStmtInBlock(BasicBlock* block, Statement* stmt)
    {
        return ((stmt == nullptr) || (stmt == block->firstStmt())) ? nullptr : stmt->GetPrevStmt();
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

    static bool IsNopTree(GenTree* tree)
    {
        return tree->IsNothingNode() ||
               (tree->OperIs(GT_COMMA) && IsNopTree(tree->gtGetOp1()) && IsNopTree(tree->gtGetOp2()));
    }

    static bool IsAsyncContextArg(WellKnownArg wka)
    {
        return (wka == WellKnownArg::AsyncResumedDef) || (wka == WellKnownArg::AsyncResumedUse) ||
               (wka == WellKnownArg::AsyncExecutionContext) || (wka == WellKnownArg::AsyncSynchronizationContext);
    }

    bool HasOtherLocalReferences(unsigned lclNum, Statement* first, Statement* second)
    {
        auto refersToLocal = [lclNum](GenTree* node) {
            return node->OperIsAnyLocal() && (node->AsLclVarCommon()->GetLclNum() == lclNum);
        };
        for (BasicBlock* b : m_compiler->Blocks())
        {
            for (Statement* s : b->Statements())
            {
                if ((s != first) && (s != second) &&
                    (m_compiler->gtFindNodeInTree<GTF_EMPTY>(s->GetRootNode(), refersToLocal) != nullptr))
                {
                    return true;
                }
            }
        }
        return false;
    }

    BasicBlock* InsertCheck(BasicBlock* guard, Statement* stmt)
    {
        GenTree** firstUse = GetAwaitCallUse(stmt);
        if ((firstUse == nullptr) || ((*firstUse)->AsCall()->gtCallType != CT_USER_FUNC))
        {
            return nullptr;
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
                (firstCall->gtArgs.CountUserArgs() != 2) || !m_compiler->eeIsIntrinsic(firstCall->gtCallMethHnd) ||
                (m_compiler->lookupNamedIntrinsic(firstCall->gtCallMethHnd) !=
                 NI_System_Threading_Tasks_Task_ConfigureAwait))
            {
                return nullptr;
            }

            CORINFO_SIG_INFO     cfgSig;
            CORINFO_CLASS_HANDLE argCls;
            m_compiler->info.compCompHnd->getMethodSig(firstCall->gtCallMethHnd, &cfgSig);
            if ((cfgSig.numArgs != 1) ||
                (strip(m_compiler->info.compCompHnd->getArgType(&cfgSig, cfgSig.args, &argCls)) != CORINFO_TYPE_BOOL))
            {
                return nullptr;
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
                return nullptr;
            }

            awaitCall = (*awaitUse)->AsCall();
            if (awaitCall->gtArgs.CountUserArgs() != 1)
            {
                return nullptr;
            }

            GenTree* configured = awaitCall->gtArgs.GetUserArgByIndex(0)->GetNode();
            if (retBuffer == nullptr)
            {
                if (configured != configResult)
                {
                    return nullptr;
                }
            }
            else
            {
                GenTree* addr = retBuffer->GetNode();
                if (!configured->OperIs(GT_LCL_VAR) || !addr->OperIs(GT_LCL_ADDR) ||
                    (addr->AsLclVarCommon()->GetLclOffs() != 0) ||
                    (configured->AsLclVar()->GetLclNum() != addr->AsLclVarCommon()->GetLclNum()) ||
                    HasOtherLocalReferences(configured->AsLclVar()->GetLclNum(), stmt, awaitStmt))
                {
                    return nullptr;
                }
            }

            options = firstCall->gtArgs.GetUserArgByIndex(1)->GetNode();
            if (!options->OperIs(GT_LCL_VAR, GT_CNS_INT))
            {
                return nullptr;
            }
        }

        if (!m_compiler->fgIsAsyncAwaitOptCandidate(awaitCall) || awaitCall->IsGuardedDevirtualizationCandidate() ||
            (awaitCall->gtArgs.CountUserArgs() != 1))
        {
            return nullptr;
        }

        for (CallArg& arg : awaitCall->gtArgs.Args())
        {
            if (!arg.IsUserArg() && ((arg.GetNode()->gtFlags & GTF_ALL_EFFECT) != 0))
            {
                return nullptr;
            }
        }

        CallArg*   awaitRetBuffer = awaitCall->gtArgs.GetRetBufferArg();
        Statement* lastSlowStmt   = awaitStmt;
        if (awaitRetBuffer != nullptr)
        {
            GenTree* addr = awaitRetBuffer->GetNode();
            if (!awaitCall->TypeIs(TYP_VOID) || !addr->OperIs(GT_LCL_ADDR) ||
                (addr->AsLclVarCommon()->GetLclOffs() != 0))
            {
                return nullptr;
            }
            if (awaitCall->IsInlineCandidate())
            {
                lastSlowStmt = awaitStmt->GetNextStmt();
                if ((lastSlowStmt == nullptr) ||
                    (lastSlowStmt->GetRootNode() != awaitCall->GetSingleInlineCandidateInfo()->retExpr))
                {
                    return nullptr;
                }
            }
        }

        const DebugInfo& debugInfo = awaitStmt->GetDebugInfo();
        if (!m_compiler->impCheckOptimizeAwait(debugInfo.GetLocation().GetOffset()))
        {
            return nullptr;
        }

        Statement* firstSlowStmt = stmt;
        CallArg*   taskArg       = firstCall->gtArgs.GetUserArgByIndex(0);
        GenTree*   task          = taskArg->GetNode();
        if ((options != nullptr) && task->OperIs(GT_LCL_ADDR) && (task->AsLclFld()->GetLclOffs() == 0))
        {
            unsigned lclNum = task->AsLclVarCommon()->GetLclNum();
            if (!varTypeIsStruct(m_compiler->lvaGetDesc(lclNum)))
            {
                return nullptr;
            }
            task = m_compiler->gtNewLclvNode(lclNum, m_compiler->lvaGetActualType(lclNum));
            if (stmt != guard->firstStmt())
            {
                Statement* previous = stmt->GetPrevStmt();
                GenTree*   copy     = previous->GetRootNode();
                if (copy->OperIs(GT_STORE_LCL_VAR) && (copy->AsLclVar()->GetLclNum() == lclNum) &&
                    copy->Data()->OperIs(GT_LCL_VAR) && !HasOtherLocalReferences(lclNum, previous, stmt))
                {
                    task          = copy->Data();
                    firstSlowStmt = previous;
                }
            }
        }
        else if (!task->TypeIs(TYP_REF, TYP_STRUCT))
        {
            return nullptr;
        }

        if ((options == nullptr) && varTypeIsStruct(task))
        {
            CORINFO_CLASS_HANDLE taskClass = taskArg->GetSignatureClassHandle();
            const char*          className =
                (taskClass == NO_CLASS_HANDLE) ? nullptr : m_compiler->getClassNameFromMetadata(taskClass, nullptr);
            if ((className == nullptr) ||
                ((strcmp(className, "ValueTask") != 0) && (strcmp(className, "ValueTask`1") != 0)))
            {
                return nullptr;
            }
        }

        if (!task->OperIs(GT_LCL_VAR))
        {
            bool canProducePushableCall = task->OperIs(GT_RET_EXPR) || (task->IsCall() && !task->AsCall()->IsAsync() &&
                                                                        (task->AsCall()->gtCallType == CT_USER_FUNC));
            if (!canProducePushableCall)
            {
                return nullptr;
            }

            unsigned temp  = m_compiler->lvaGrabTemp(false DEBUGARG("Await operand"));
            GenTree* store = m_compiler->gtNewTempStore(temp, task);
            m_compiler->fgInsertStmtBefore(guard, stmt, m_compiler->gtNewStmt(store, debugInfo));
            taskArg->SetEarlyNode(m_compiler->gtNewLclvNode(temp, m_compiler->lvaGetActualType(temp)));
            task = taskArg->GetNode();
        }

        var_types            retType     = awaitCall->gtReturnType;
        CORINFO_CLASS_HANDLE retCls      = NO_CLASS_HANDLE;
        GenTree*             retAddrNode = nullptr;
        unsigned             resultLcl   = BAD_VAR_NUM;
        if (awaitRetBuffer != nullptr)
        {
            retAddrNode = m_compiler->gtCloneExpr(awaitRetBuffer->GetNode());
            retCls      = awaitCall->gtRetClsHnd;
        }
        else if (retType != TYP_VOID)
        {
            resultLcl = m_compiler->lvaGrabTemp(false DEBUGARG("Await result"));
            if (varTypeIsStruct(retType))
            {
                retCls = awaitCall->gtRetClsHnd;
                if (retCls == NO_CLASS_HANDLE)
                {
                    CORINFO_SIG_INFO awaitSig;
                    m_compiler->info.compCompHnd->getMethodSig(awaitCall->gtCallMethHnd, &awaitSig);
                    retCls = awaitSig.retTypeClass;
                }
                m_compiler->lvaSetStruct(resultLcl, retCls, false);
            }
            else
            {
                m_compiler->lvaGetDesc(resultLcl)->lvType = retType;
            }

            if (awaitCall->IsInlineCandidate())
            {
                InlineCandidateInfo* candidate = awaitCall->GetSingleInlineCandidateInfo();
                GenTreeRetExpr*      original  = candidate->retExpr;
                candidate->retExpr = m_compiler->gtNewInlineCandidateReturnExpr(awaitCall, original->TypeGet());
                GenTree* store     = m_compiler->gtNewTempStore(resultLcl, candidate->retExpr);
                lastSlowStmt       = m_compiler->gtNewStmt(store, debugInfo);
                m_compiler->fgInsertStmtAfter(guard, awaitStmt, lastSlowStmt);
                original->gtSubstExpr = m_compiler->gtNewLclvNode(resultLcl, m_compiler->lvaGetActualType(resultLcl));
                original->gtSubstBB   = nullptr;
            }
            else
            {
                GenTree* store = m_compiler->gtNewTempStore(resultLcl, awaitCall);
                lastSlowStmt   = m_compiler->gtNewStmt(store, debugInfo);
                m_compiler->fgInsertStmtBefore(guard, awaitStmt, lastSlowStmt);
                *awaitUse = m_compiler->gtNewLclvNode(resultLcl, m_compiler->lvaGetActualType(resultLcl));
                m_compiler->gtUpdateStmtSideEffects(awaitStmt);
                if (stmt == awaitStmt)
                {
                    firstSlowStmt = lastSlowStmt;
                }
            }
        }

        var_types callNodeType = TYP_VOID;
        if (resultLcl != BAD_VAR_NUM)
        {
            callNodeType = varTypeIsStruct(retType) ? m_compiler->lvaGetActualType(resultLcl) : genActualType(retType);
        }

        GenTreeCall* availCall  = m_compiler->gtNewHelperCallNode(JIT_HELP_ASYNC_RESULT_AVAILABLE, callNodeType);
        availCall->gtReturnType = (retAddrNode != nullptr) ? TYP_STRUCT : retType;
        availCall->gtRetClsHnd  = retCls;

        if (retAddrNode != nullptr)
        {
            availCall->gtArgs.PushBack(m_compiler,
                                       NewCallArg::Primitive(retAddrNode).WellKnown(WellKnownArg::RetBuffer));
            availCall->gtCallMoreFlags |= GTF_CALL_M_RETBUFFARG;
        }

        GenTree* awaitable = m_compiler->gtCloneExpr(task);
        availCall->gtArgs.PushBack(m_compiler, varTypeIsStruct(awaitable)
                                                   ? NewCallArg::Struct(awaitable, awaitable->TypeGet(),
                                                                        awaitable->GetLayout(m_compiler))
                                                   : NewCallArg::Primitive(awaitable));
        if (options != nullptr)
        {
            availCall->gtArgs.PushBack(m_compiler, NewCallArg::Primitive(m_compiler->gtCloneExpr(options), TYP_INT));
        }

        unsigned readyLcl                               = m_compiler->lvaGrabTemp(false DEBUGARG("Await ready"));
        m_compiler->lvaGetDesc(readyLcl)->lvType        = TYP_INT;
        m_compiler->lvaGetDesc(readyLcl)->lvHasLdAddrOp = true;
        availCall->gtArgs.PushBack(m_compiler, NewCallArg::Primitive(m_compiler->gtNewLclAddrNode(readyLcl, 0))
                                                   .WellKnown(WellKnownArg::AsyncReadyDef));

        for (CallArg& arg : awaitCall->gtArgs.Args())
        {
            WellKnownArg wka = arg.GetWellKnownArg();
            if (IsAsyncContextArg(wka))
            {
                availCall->gtArgs
                    .PushBack(m_compiler, NewCallArg::Primitive(m_compiler->gtCloneExpr(arg.GetNode())).WellKnown(wka));
            }
        }

        AsyncCallInfo* availAsyncInfo              = new (m_compiler, CMK_Async) AsyncCallInfo();
        availAsyncInfo->CallAsyncDebugInfo         = debugInfo;
        availAsyncInfo->InlineFrameContextHandling = awaitCall->GetAsyncInfo().InlineFrameContextHandling;
        availAsyncInfo->IsTailAwait                = awaitCall->GetAsyncInfo().IsTailAwait;
        const bool isTransparent                   = m_compiler->eeIsIntrinsic(awaitCall->gtCallMethHnd) &&
                                   (m_compiler->lookupNamedIntrinsic(awaitCall->gtCallMethHnd) ==
                                    NI_System_Runtime_CompilerServices_AsyncHelpers_TransparentAwait);
        availAsyncInfo->ContinuationContextHandling = isTransparent
                                                          ? awaitCall->GetAsyncInfo().ContinuationContextHandling
                                                          : ContinuationContextHandling::ContinueOnCapturedContext;
        availCall->SetIsAsync(availAsyncInfo);
        m_compiler->gtUpdateNodeSideEffects(availCall);

        GenTree* callRoot = (resultLcl != BAD_VAR_NUM)
                                ? static_cast<GenTree*>(m_compiler->gtNewStoreLclVarNode(resultLcl, availCall))
                                : static_cast<GenTree*>(availCall);
        GenTree* test     = m_compiler->gtNewOperNode(GT_NE, TYP_INT, m_compiler->gtNewLclvNode(readyLcl, TYP_INT),
                                                      m_compiler->gtNewIconNode(0));
        test->gtFlags |= GTF_RELOP_JMP_USED;

        BasicBlock* slow     = (firstSlowStmt == guard->firstStmt())
                                   ? m_compiler->fgSplitBlockAtBeginning(guard)
                                   : m_compiler->fgSplitBlockAfterStatement(guard, firstSlowStmt->GetPrevStmt());
        BasicBlock* join     = m_compiler->fgSplitBlockAfterStatement(slow, lastSlowStmt);
        FlowEdge*   slowEdge = guard->GetTargetEdge();
        FlowEdge*   fastEdge = m_compiler->fgAddRefPred(join, guard);
        fastEdge->setLikelihood(0.0);
        guard->SetCond(fastEdge, slowEdge);
        m_compiler->fgInsertStmtAtEnd(guard, m_compiler->gtNewStmt(callRoot, debugInfo));
        m_compiler->fgInsertStmtAtEnd(guard, m_compiler->gtNewStmt(m_compiler->gtNewOperNode(GT_JTRUE, TYP_VOID, test),
                                                                   debugInfo));

        m_compiler->impInlineRoot()->compHasAsyncResultAvailable = true;
        JITDUMP("Inserted JIT_HELP_ASYNC_RESULT_AVAILABLE [%06u] in " FMT_BB " (fast -> " FMT_BB ", slow -> " FMT_BB
                ")\n",
                m_compiler->dspTreeID(availCall), guard->bbNum, join->bbNum, slow->bbNum);

        return join;
    }

    GenTree* BuildRetAddrStore(GenTree* retAddr, var_types retType, ClassLayout* retLayout, unsigned srcLclNum)
    {
        var_types loadType =
            varTypeIsStruct(retType) ? m_compiler->lvaGetDesc(srcLclNum)->TypeGet() : genActualType(retType);
        GenTree* srcLoad = m_compiler->gtNewLclvNode(srcLclNum, loadType);

        if (retAddr->OperIs(GT_LCL_ADDR) && (retAddr->AsLclFld()->GetLclOffs() == 0))
        {
            return m_compiler->gtNewStoreLclVarNode(retAddr->AsLclVarCommon()->GetLclNum(), srcLoad);
        }

        if (varTypeIsStruct(retType))
        {
            assert(retLayout != nullptr);
            return m_compiler->gtNewStoreBlkNode(retLayout, retAddr, srcLoad);
        }

        return m_compiler->gtNewStoreIndNode(retType, retAddr, srcLoad);
    }

    void FoldCondBranchToTarget(BasicBlock* block, Statement* branchStmt, bool takeTrue)
    {
        assert(block->KindIs(BBJ_COND));
        FlowEdge* keptEdge    = takeTrue ? block->GetTrueEdge() : block->GetFalseEdge();
        FlowEdge* removedEdge = takeTrue ? block->GetFalseEdge() : block->GetTrueEdge();

        m_compiler->fgRemoveRefPred(removedEdge);
        block->SetKindAndTargetEdge(BBJ_ALWAYS, keptEdge);
        keptEdge->setLikelihood(1.0);

        if (branchStmt != nullptr)
        {
            m_compiler->fgRemoveStmt(block, branchStmt);
        }

        m_compiler->fgModified = true;
    }

    void FinalizeStmt(Statement* stmt)
    {
        m_compiler->gtUpdateStmtSideEffects(stmt);
        if (m_compiler->fgNodeThreading == NodeThreading::AllLocals)
        {
            m_compiler->fgSequenceLocals(stmt);
        }
    }

    bool ResolveContextHandling(GenTreeCall* avail, ContinuationContextHandling* outHandling)
    {
        if (avail->gtArgs.CountUserArgs() == 2)
        {
            GenTree* opt = avail->gtArgs.GetUserArgByIndex(1)->GetNode();
            if (!opt->IsIntegralConst(0) && !opt->IsIntegralConst(1))
            {
                return false;
            }
            *outHandling = opt->IsIntegralConst(0) ? ContinuationContextHandling::ContinueOnThreadPool
                                                   : ContinuationContextHandling::ContinueOnCapturedContext;
            return true;
        }

        *outHandling = avail->GetAsyncInfo().ContinuationContextHandling;
        return true;
    }

    bool TryClassifyCallDef(GenTreeCall* origCall, var_types awaitRetType, ClassLayout* awaitRetLayout, DefSite* outDef)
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

        var_types            asyncRetType = JITtype2varType(asyncSig.retType);
        CORINFO_CLASS_HANDLE awaitRetCls =
            (awaitRetLayout != nullptr) ? awaitRetLayout->GetClassHandle() : NO_CLASS_HANDLE;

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

    bool IsPureInterveningStmt(BasicBlock* block, Statement* stmt, unsigned targetLcl)
    {
        GenTree* root = stmt->GetRootNode();
        if (IsNopTree(root))
        {
            return true;
        }

        auto referencesTarget = [targetLcl](GenTree* node) -> bool {
            return node->OperIsAnyLocal() && (node->AsLclVarCommon()->GetLclNum() == targetLcl);
        };
        if (m_compiler->gtFindNodeInTree<GTF_EMPTY>(root, referencesTarget) != nullptr)
        {
            return false;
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

    bool TryMatchDefOfLocal(BasicBlock*  block,
                            Statement*   stmt,
                            unsigned     targetLcl,
                            var_types    awaitRetType,
                            ClassLayout* awaitRetLayout,
                            DefSite*     outDef)
    {
        GenTree*     root = stmt->GetRootNode();
        GenTreeCall* call = nullptr;
        if (root->OperIs(GT_STORE_LCL_VAR) && (root->AsLclVarCommon()->GetLclNum() == targetLcl))
        {
            if (root->Data()->IsCall())
            {
                call = root->Data()->AsCall();
            }
        }
        else if (root->IsCall() && root->AsCall()->gtArgs.HasRetBuffer())
        {
            GenTree* retBuf = root->AsCall()->gtArgs.GetRetBufferArg()->GetNode();
            if (retBuf->OperIs(GT_LCL_ADDR) && (retBuf->AsLclVarCommon()->GetLclNum() == targetLcl) &&
                (retBuf->AsLclFld()->GetLclOffs() == 0))
            {
                call = root->AsCall();
            }
            else
            {
                return false;
            }
        }
        else
        {
            return false;
        }

        outDef->Block = block;
        outDef->Stmt  = stmt;
        if (call != nullptr)
        {
            TryClassifyCallDef(call, awaitRetType, awaitRetLayout, outDef);
        }
        return true;
    }

    bool CollectReachingDefs(BasicBlock*                  checkBlock,
                             Statement*                   checkStmt,
                             BasicBlock*                  trueTarget,
                             unsigned                     targetLcl,
                             var_types                    awaitRetType,
                             ClassLayout*                 awaitRetLayout,
                             jitstd::vector<Statement*>&  copyStmts,
                             jitstd::vector<BasicBlock*>& visitedBlocks,
                             jitstd::vector<DefSite>&     defSites,
                             unsigned*                    outFallbackCount)
    {
        struct WorkItem
        {
            BasicBlock* Block;
            Statement*  StartStmt;
            unsigned    LclNum;
        };

        struct VisitedKey
        {
            BasicBlock* Block;
            unsigned    LclNum;

            bool operator==(const VisitedKey& other) const
            {
                return (Block == other.Block) && (LclNum == other.LclNum);
            }
        };

        jitstd::vector<VisitedKey> visited(m_compiler->getAllocator(CMK_Async));
        ArrayStack<WorkItem>       worklist(m_compiler->getAllocator(CMK_Async));
        worklist.Push({checkBlock, GetPrevStmtInBlock(checkBlock, checkStmt), targetLcl});

        while (!worklist.Empty())
        {
            WorkItem item = worklist.Pop();
            if ((item.Block->bbTryIndex != checkBlock->bbTryIndex) ||
                (item.Block->bbHndIndex != checkBlock->bbHndIndex))
            {
                (*outFallbackCount)++;
                continue;
            }

            unsigned curLcl            = item.LclNum;
            bool     foundDefOrBarrier = false;
            for (Statement* s = item.StartStmt; s != nullptr; s = GetPrevStmtInBlock(item.Block, s))
            {
                GenTree* root = s->GetRootNode();
                if (root->OperIs(GT_STORE_LCL_VAR) && (root->AsLclVarCommon()->GetLclNum() == curLcl) &&
                    root->Data()->OperIs(GT_LCL_VAR))
                {
                    unsigned   srcLcl = root->Data()->AsLclVarCommon()->GetLclNum();
                    LclVarDsc* srcDsc = m_compiler->lvaGetDesc(srcLcl);
                    if ((srcLcl != curLcl) && !srcDsc->IsAddressExposed() && !srcDsc->lvPinned && srcDsc->lvTracked &&
                        !VarSetOps::IsMember(m_compiler, trueTarget->bbLiveIn, srcDsc->lvVarIndex))
                    {
                        if (!Contains(copyStmts, s))
                        {
                            copyStmts.push_back(s);
                        }
                        curLcl = srcLcl;
                        continue;
                    }
                }

                DefSite def;
                if (TryMatchDefOfLocal(item.Block, s, curLcl, awaitRetType, awaitRetLayout, &def))
                {
                    if (def.IsConvertible)
                    {
                        bool alreadyFound = false;
                        for (const DefSite& existing : defSites)
                        {
                            if (existing.Stmt == def.Stmt)
                            {
                                alreadyFound = true;
                                break;
                            }
                        }
                        if (!alreadyFound)
                        {
                            defSites.push_back(def);
                        }
                    }
                    else
                    {
                        (*outFallbackCount)++;
                    }
                    foundDefOrBarrier = true;
                    break;
                }

                if (!IsPureInterveningStmt(item.Block, s, curLcl))
                {
                    (*outFallbackCount)++;
                    foundDefOrBarrier = true;
                    break;
                }
            }

            if (foundDefOrBarrier)
            {
                continue;
            }

            if ((item.Block == m_compiler->fgFirstBB) || (item.Block->bbPreds == nullptr))
            {
                (*outFallbackCount)++;
                continue;
            }

            for (FlowEdge* predEdge : item.Block->PredEdges())
            {
                BasicBlock* pred = predEdge->getSourceBlock();
                if (pred == checkBlock)
                {
                    return false;
                }
                VisitedKey key{pred, curLcl};
                if (!Contains(visited, key))
                {
                    if (visited.size() >= MaxVisitedBlocks)
                    {
                        return false;
                    }
                    visited.push_back(key);
                    if (!Contains(visitedBlocks, pred))
                    {
                        visitedBlocks.push_back(pred);
                    }
                    worklist.Push({pred, pred->lastStmt(), curLcl});
                }
            }
        }

        if (defSites.empty())
        {
            return false;
        }

        // For non-redirectable paths, verify visited predecessor blocks post-dominate into checkBlock.
        for (BasicBlock* b : visitedBlocks)
        {
            if (b->NumSucc() == 0)
            {
                return false;
            }
            for (BasicBlock* succ : b->Succs())
            {
                if ((succ != checkBlock) && !Contains(visitedBlocks, succ))
                {
                    return false;
                }
            }
        }

        return true;
    }

    void RewriteCallDefToAsyncVariant(DefSite&                    def,
                                      GenTreeCall*                avail,
                                      ContinuationContextHandling targetContextHandling,
                                      unsigned                    resultLcl)
    {
        GenTreeCall* call = def.Call;
        assert(!call->gtArgs.AreArgsComplete());

        CallArg* oldRetBuf = call->gtArgs.GetRetBufferArg();
        if (oldRetBuf != nullptr)
        {
            call->gtArgs.Remove(oldRetBuf);
        }
        call->gtCallMoreFlags &= ~(GTF_CALL_M_RETBUFFARG | GTF_CALL_M_RETBUFFARG_LCLOPT | GTF_CALL_M_IMPLICIT_TAILCALL);
        call->gtRetClsHnd = NO_CLASS_HANDLE;
#if FEATURE_MULTIREG_RET
        call->gtReturnTypeDesc = ReturnTypeDesc();
#endif

        call->gtCallMethHnd  = def.AsyncVariantHnd;
        var_types newRetType = JITtype2varType(def.AsyncVariantSig.retType);
        call->gtReturnType   = newRetType;
        call->gtType         = (newRetType == TYP_VOID) ? TYP_VOID : genActualType(newRetType);

#if defined(DEBUG) || defined(TARGET_WASMARCH)
        call->callSig = new (m_compiler,
#ifdef TARGET_WASMARCH
                             CMK_ASTNode
#else
                             CMK_DebugOnly
#endif
                             ) CORINFO_SIG_INFO(def.AsyncVariantSig);
#endif

        if (def.AsyncVariantSig.hasTypeArg() && (def.AsyncVariantSig.sigInst.methInstCount > 0))
        {
            CallArg* instArg = call->gtArgs.FindWellKnownArg(WellKnownArg::InstParam);
            assert(instArg != nullptr);
            instArg->SetEarlyNode(m_compiler->gtNewIconHandleNode((size_t)def.AsyncVariantHnd, GTF_ICON_METHOD_HDL));
        }

        NewCallArg asyncContArg =
            NewCallArg::Primitive(m_compiler->gtNewNull(), TYP_REF).WellKnown(WellKnownArg::AsyncContinuation);
        if (Target::g_tgtArgOrder == Target::ARG_ORDER_R2L)
        {
            CallArg* afterArg = call->gtArgs.FindWellKnownArg(WellKnownArg::InstParam);
            if (afterArg == nullptr)
            {
                afterArg = call->gtArgs.GetThisArg();
            }
            if (afterArg != nullptr)
            {
                call->gtArgs.InsertAfter(m_compiler, afterArg, asyncContArg);
            }
            else
            {
                call->gtArgs.PushFront(m_compiler, asyncContArg);
            }
        }
        else
        {
            call->gtArgs.PushBack(m_compiler, asyncContArg);
        }

        for (CallArg& arg : avail->gtArgs.Args())
        {
            WellKnownArg wka = arg.GetWellKnownArg();
            if (IsAsyncContextArg(wka))
            {
                GenTree* cloned = m_compiler->gtCloneExpr(arg.GetNode());
                cloned->gtFlags &= ~GTF_VAR_DEATH;
                if (wka == WellKnownArg::AsyncResumedDef)
                {
                    cloned->gtFlags &= ~(GTF_VAR_DEF | GTF_VAR_USEASG);
                }
                call->gtArgs.PushBack(m_compiler, NewCallArg::Primitive(cloned).WellKnown(wka));
                call->gtFlags |= cloned->gtFlags & GTF_ALL_EFFECT;
            }
        }

        AsyncCallInfo* asyncInfo               = new (m_compiler, CMK_Async) AsyncCallInfo();
        asyncInfo->CallAsyncDebugInfo          = avail->GetAsyncInfo().CallAsyncDebugInfo;
        asyncInfo->ContinuationContextHandling = targetContextHandling;
        asyncInfo->InlineFrameContextHandling  = avail->GetAsyncInfo().InlineFrameContextHandling;

        CallArg* resumedDef = call->gtArgs.FindWellKnownArg(WellKnownArg::AsyncResumedDef);
        if ((resumedDef != nullptr) && resumedDef->GetNode()->OperIs(GT_LCL_ADDR))
        {
            asyncInfo->DefinesResumedIndicator = true;
            resumedDef->GetNode()->gtFlags |= GTF_VAR_DEF;
            call->gtFlags |= GTF_ASG;
        }

        if (avail->GetAsyncInfo().IsTailAwait && !def.IsCovariantVoid &&
            (call->gtReturnType == m_compiler->info.compRetType))
        {
            CORINFO_METHOD_HANDLE exactCalleeHnd = call->IsVirtual() ? nullptr : def.AsyncVariantHnd;
            asyncInfo->IsTailAwait =
                m_compiler->info.compCompHnd->canTailCall(m_compiler->info.compMethodHnd, def.AsyncVariantHnd,
                                                          exactCalleeHnd, /* fIsTailPrefix */ false);
        }

        call->SetIsAsync(asyncInfo);

        unsigned dstLcl  = def.IsCovariantVoid ? BAD_VAR_NUM : resultLcl;
        GenTree* newRoot = call;
        if (varTypeIsStruct(newRetType))
        {
            call->gtRetClsHnd = def.AsyncVariantSig.retTypeClass;
            var_types simdRet = m_compiler->impNormStructType(call->gtRetClsHnd);
            if (simdRet != call->TypeGet())
            {
                call->ChangeType(simdRet);
            }

#if FEATURE_MULTIREG_RET
            call->InitializeStructReturnType(m_compiler, call->gtRetClsHnd, call->GetUnmanagedCallConv());
#endif

            Compiler::structPassingKind howToReturnStruct;
            m_compiler->getReturnTypeForStruct(call->gtRetClsHnd, call->GetUnmanagedCallConv(), &howToReturnStruct);
            if (howToReturnStruct == Compiler::SPK_ByReference)
            {
                call->gtCallMoreFlags |= GTF_CALL_M_RETBUFFARG | GTF_CALL_M_RETBUFFARG_LCLOPT;
                unsigned retBufLcl = dstLcl;
                if (retBufLcl == BAD_VAR_NUM)
                {
                    retBufLcl = m_compiler->lvaGrabTemp(true DEBUGARG("Discarded covariant async struct result"));
                    m_compiler->lvaSetStruct(retBufLcl, call->gtRetClsHnd, false);
                }

                GenTree* retBufAddr = m_compiler->gtNewLclAddrNode(retBufLcl, 0);
                retBufAddr->gtFlags |= GTF_VAR_DEF;
                INDEBUG(m_compiler->lvaGetDesc(retBufLcl)->SetDefinedViaAddress(true));
                m_compiler->lvaSetHiddenBufferStructArg(retBufLcl);
                call->gtFlags |= GTF_ASG;

                call->gtArgs.InsertAfterThisOrFirst(m_compiler, NewCallArg::Primitive(retBufAddr)
                                                                    .WellKnown(WellKnownArg::RetBuffer));
                call->gtType = TYP_VOID;
                newRoot      = call;
            }
            else if (dstLcl != BAD_VAR_NUM)
            {
                newRoot = m_compiler->gtNewStoreLclVarNode(dstLcl, call);
            }
        }
        else if (dstLcl != BAD_VAR_NUM)
        {
            newRoot = m_compiler->gtNewStoreLclVarNode(dstLcl, call);
        }

        def.Stmt->SetRootNode(newRoot);
        FinalizeStmt(def.Stmt);

        JITDUMP("  Rewrote def in " FMT_BB " to direct runtime-async call [%06u] (%s)\n", def.Block->bbNum,
                m_compiler->dspTreeID(call), m_compiler->eeGetMethodFullName(def.AsyncVariantHnd));
    }

    bool ProcessCheck(BasicBlock* block, Statement* stmt, GenTreeCall* avail, bool* outRemovedBranch)
    {
        CallArg* readyDefArg = avail->gtArgs.FindWellKnownArg(WellKnownArg::AsyncReadyDef);
        unsigned readyLcl    = ((readyDefArg != nullptr) && readyDefArg->GetNode()->OperIs(GT_LCL_ADDR))
                                   ? readyDefArg->GetNode()->AsLclVarCommon()->GetLclNum()
                                   : BAD_VAR_NUM;

        Statement* branchStmt = stmt->GetNextStmt();
        bool       isJTrue    = false;
        bool       invert     = false;
        if ((readyLcl != BAD_VAR_NUM) && block->KindIs(BBJ_COND) && (branchStmt == block->lastStmt()) &&
            branchStmt->GetRootNode()->OperIs(GT_JTRUE))
        {
            GenTree* cond = branchStmt->GetRootNode()->gtGetOp1();
            if (cond->OperIs(GT_NE, GT_EQ))
            {
                GenTree* op1 = cond->gtGetOp1();
                GenTree* op2 = cond->gtGetOp2();
                if ((op1->OperIs(GT_LCL_VAR) && (op1->AsLclVarCommon()->GetLclNum() == readyLcl) &&
                     op2->IsIntegralConst(0)) ||
                    (op2->OperIs(GT_LCL_VAR) && (op2->AsLclVarCommon()->GetLclNum() == readyLcl) &&
                     op1->IsIntegralConst(0)))
                {
                    isJTrue = true;
                    invert  = cond->OperIs(GT_EQ);
                }
            }
        }

        auto bailOut = [&]() -> bool {
            if (isJTrue)
            {
                JITDUMP("Folding unoptimized JIT_HELP_ASYNC_RESULT_AVAILABLE [%06u] in " FMT_BB " to false\n",
                        m_compiler->dspTreeID(avail), block->bbNum);
                m_compiler->fgRemoveStmt(block, stmt);
                FoldCondBranchToTarget(block, branchStmt, /* takeTrue */ invert);
                *outRemovedBranch = true;
                return true;
            }

            if (readyLcl != BAD_VAR_NUM)
            {
                stmt->SetRootNode(m_compiler->gtNewStoreLclVarNode(readyLcl, m_compiler->gtNewIconNode(0)));
            }
            else
            {
                stmt->SetRootNode(m_compiler->gtNewNothingNode());
            }
            FinalizeStmt(stmt);
            m_compiler->fgModified = true;
            return true;
        };

        GenTree* awaitable = avail->gtArgs.GetUserArgByIndex(0)->GetNode();
        if (!awaitable->OperIs(GT_LCL_VAR))
        {
            return bailOut();
        }

        var_types    retType = avail->gtReturnType;
        ClassLayout* retLayout =
            (avail->gtRetClsHnd != NO_CLASS_HANDLE) ? m_compiler->typGetObjLayout(avail->gtRetClsHnd) : nullptr;
        GenTree* retAddr       = nullptr;
        unsigned resultLcl     = BAD_VAR_NUM;
        bool     storeDirectly = false;
        if (avail->gtArgs.HasRetBuffer())
        {
            retAddr = avail->gtArgs.GetRetBufferArg()->GetNode();
            if (retAddr->OperIs(GT_LCL_ADDR) && (retAddr->AsLclFld()->GetLclOffs() == 0))
            {
                resultLcl     = retAddr->AsLclVarCommon()->GetLclNum();
                storeDirectly = true;
            }
        }
        else if (retType != TYP_VOID)
        {
            GenTree* root = stmt->GetRootNode();
            if (!root->OperIs(GT_STORE_LCL_VAR) || (root->Data() != avail))
            {
                return bailOut();
            }
            resultLcl     = root->AsLclVarCommon()->GetLclNum();
            storeDirectly = true;
        }

        ContinuationContextHandling targetHandling = ContinuationContextHandling::ContinueOnCapturedContext;
        if (!ResolveContextHandling(avail, &targetHandling))
        {
            return bailOut();
        }

        BasicBlock* trueTarget = isJTrue ? (invert ? block->GetFalseTarget() : block->GetTrueTarget()) : nullptr;
        if (trueTarget == nullptr)
        {
            return bailOut();
        }

        unsigned   targetLcl = awaitable->AsLclVarCommon()->GetLclNum();
        LclVarDsc* targetDsc = m_compiler->lvaGetDesc(targetLcl);
        if (targetDsc->IsAddressExposed() || targetDsc->lvPinned || !targetDsc->lvTracked ||
            VarSetOps::IsMember(m_compiler, trueTarget->bbLiveIn, targetDsc->lvVarIndex))
        {
            return bailOut();
        }

        jitstd::vector<Statement*>  copyStmts(m_compiler->getAllocator(CMK_Async));
        jitstd::vector<BasicBlock*> visitedBlocks(m_compiler->getAllocator(CMK_Async));
        jitstd::vector<DefSite>     defSites(m_compiler->getAllocator(CMK_Async));
        unsigned                    numFallback = 0;
        if (!CollectReachingDefs(block, stmt, trueTarget, targetLcl, retType, retLayout, copyStmts, visitedBlocks,
                                 defSites, &numFallback))
        {
            return bailOut();
        }

        bool canRedirectDirectly = true;
        for (Statement* s = block->firstStmt(); (s != nullptr) && (s != stmt); s = s->GetNextStmt())
        {
            if (!IsNopTree(s->GetRootNode()) && !Contains(copyStmts, s))
            {
                canRedirectDirectly = false;
                break;
            }
        }
        if (canRedirectDirectly)
        {
            bool anyIndirectTarget = false;
            for (const DefSite& def : defSites)
            {
                if ((def.Block == block) || !def.Block->KindIs(BBJ_ALWAYS))
                {
                    canRedirectDirectly = false;
                    break;
                }
                if (!def.Block->TargetIs(block))
                {
                    anyIndirectTarget = true;
                }
            }

            if (canRedirectDirectly && anyIndirectTarget)
            {
                for (BasicBlock* b : visitedBlocks)
                {
                    bool isDefBlock = false;
                    for (const DefSite& def : defSites)
                    {
                        if (def.Block == b)
                        {
                            isDefBlock = true;
                            break;
                        }
                    }
                    if (isDefBlock)
                    {
                        continue;
                    }
                    for (Statement* s : b->Statements())
                    {
                        if (!IsNopTree(s->GetRootNode()) && !Contains(copyStmts, s))
                        {
                            canRedirectDirectly = false;
                            break;
                        }
                    }
                    if (!canRedirectDirectly)
                    {
                        break;
                    }
                }
            }
        }

        if ((numFallback > 0) && !canRedirectDirectly)
        {
            return bailOut();
        }

        JITDUMP("Optimizing JIT_HELP_ASYNC_RESULT_AVAILABLE [%06u] in " FMT_BB " (%zu optimized, %u fallback%s)\n",
                m_compiler->dspTreeID(avail), block->bbNum, defSites.size(), numFallback,
                canRedirectDirectly ? ", direct redirect" : "");

        if ((retType != TYP_VOID) && (resultLcl == BAD_VAR_NUM))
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

        for (DefSite& def : defSites)
        {
            RewriteCallDefToAsyncVariant(def, avail, targetHandling, resultLcl);

            if (canRedirectDirectly)
            {
                if ((retAddr != nullptr) && !storeDirectly)
                {
                    GenTree* store = BuildRetAddrStore(m_compiler->gtCloneExpr(retAddr), retType, retLayout, resultLcl);
                    Statement* storeStmt = m_compiler->gtNewStmt(store, def.Stmt->GetDebugInfo());
                    m_compiler->fgInsertStmtAfter(def.Block, def.Stmt, storeStmt);
                    FinalizeStmt(storeStmt);
                }

                m_compiler->fgRedirectEdge(def.Block->TargetEdgeRef(), trueTarget);
                m_compiler->fgPgoConsistent = false;
                JITDUMP("  Redirected " FMT_BB " directly to " FMT_BB "\n", def.Block->bbNum, trueTarget->bbNum);
            }
        }

        if (canRedirectDirectly)
        {
            m_compiler->fgRemoveStmt(block, stmt);
            FoldCondBranchToTarget(block, branchStmt, /* takeTrue */ invert);
        }
        else
        {
            assert(numFallback == 0);
            for (Statement* copyStmt : copyStmts)
            {
                copyStmt->SetRootNode(m_compiler->gtNewNothingNode());
                FinalizeStmt(copyStmt);
            }
            if ((retAddr != nullptr) && !storeDirectly)
            {
                GenTree*   store     = BuildRetAddrStore(retAddr, retType, retLayout, resultLcl);
                Statement* storeStmt = m_compiler->gtNewStmt(store, stmt->GetDebugInfo());
                m_compiler->fgInsertStmtBefore(block, stmt, storeStmt);
                FinalizeStmt(storeStmt);
            }
            m_compiler->fgRemoveStmt(block, stmt);
            FoldCondBranchToTarget(block, branchStmt, /* takeTrue */ !invert);
        }

        *outRemovedBranch      = true;
        m_compiler->fgModified = true;
        return true;
    }
};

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

PhaseStatus Compiler::fgInsertAsyncResultChecks()
{
    if (!compHasAsyncAwaitCandidates || !compIsAsync() || !opts.OptimizationEnabled() || opts.IsOSR() || IsAot()
#ifdef DEBUG
        || (JitConfig.JitOptimizeAwait() == 0)
#endif
    )
    {
        return PhaseStatus::MODIFIED_NOTHING;
    }

    AsyncPushAwaits pusher(this);
    return pusher.InsertChecks() ? PhaseStatus::MODIFIED_EVERYTHING : PhaseStatus::MODIFIED_NOTHING;
}

PhaseStatus Compiler::fgAsyncPushAwaits()
{
    if (!compHasAsyncResultAvailable)
    {
        return PhaseStatus::MODIFIED_NOTHING;
    }

    assert(compIsAsync());

    AsyncPushAwaits pusher(this);
    bool            changed     = pusher.Run();
    compHasAsyncResultAvailable = false;

    if (changed)
    {
        fgInvalidateDfsTree();
        fgDfsBlocksAndRemove();
    }

    return changed ? PhaseStatus::MODIFIED_EVERYTHING : PhaseStatus::MODIFIED_NOTHING;
}
