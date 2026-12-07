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

#ifdef FEATURE_READYTORUN
        if (m_compiler->IsAot() && !call->IsVirtual())
        {
            CORINFO_CONST_LOOKUP newEntryPoint;
            m_compiler->info.compCompHnd->getFunctionEntryPoint(def.AsyncVariantHnd, &newEntryPoint);
            call->setEntryPoint(newEntryPoint);
        }
#endif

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

void Compiler::impWrapAwaitInResultCheck(Statement*           beforeSlowStmt,
                                         unsigned             taskLcl,
                                         GenTree*             options,
                                         GenTreeCall*         awaitCall,
                                         CorInfoType          retCorType,
                                         CORINFO_CLASS_HANDLE retClsHnd)
{
    var_types retType   = JITtype2varType(retCorType);
    unsigned  resultLcl = BAD_VAR_NUM;
    if (retType != TYP_VOID)
    {
        GenTree* awaitResult = impPopStack().val;
        resultLcl            = lvaGrabTemp(false DEBUGARG("Await result"));
        if (varTypeIsStruct(retType))
        {
            lvaSetStruct(resultLcl, retClsHnd, false);
        }
        else
        {
            lvaGetDesc(resultLcl)->lvType = retType;
        }
        impStoreToTemp(resultLcl, awaitResult, CHECK_SPILL_ALL);
    }

    Statement* firstSlow = (beforeSlowStmt != nullptr) ? beforeSlowStmt->GetNextStmt() : impStmtList;
    assert(firstSlow != nullptr);

    jitstd::vector<GenTree*> slowTrees(getAllocator(CMK_Async));
    for (Statement* s = firstSlow; s != nullptr; s = s->GetNextStmt())
    {
        slowTrees.push_back(s->GetRootNode());
    }

    if (beforeSlowStmt != nullptr)
    {
        beforeSlowStmt->SetNextStmt(nullptr);
        impLastStmt = beforeSlowStmt;
    }
    else
    {
        impStmtList = nullptr;
        impLastStmt = nullptr;
    }

    GenTree* slowTree = slowTrees[slowTrees.size() - 1];
    if (!slowTree->TypeIs(TYP_VOID))
    {
        slowTree = gtNewOperNode(GT_COMMA, TYP_VOID, slowTree, gtNewNothingNode());
    }
    for (size_t i = slowTrees.size() - 1; i > 0; i--)
    {
        slowTree = gtNewOperNode(GT_COMMA, TYP_VOID, slowTrees[i - 1], slowTree);
    }

    bool useRetBuf = false;
    if (varTypeIsStruct(retType))
    {
        structPassingKind passingKind;
        getReturnTypeForStruct(retClsHnd, CorInfoCallConvExtension::Managed, &passingKind);
        useRetBuf = (passingKind == SPK_ByReference);
    }

    var_types callNodeType = TYP_VOID;
    if ((resultLcl != BAD_VAR_NUM) && !useRetBuf)
    {
        callNodeType = varTypeIsStruct(retType) ? lvaGetActualType(resultLcl) : genActualType(retType);
    }

    GenTreeCall* availCall  = gtNewHelperCallNode(JIT_HELP_ASYNC_RESULT_AVAILABLE, callNodeType);
    availCall->gtReturnType = retType;
    availCall->gtRetClsHnd  = varTypeIsStruct(retType) ? retClsHnd : NO_CLASS_HANDLE;

    if (useRetBuf)
    {
        lvaGetDesc(resultLcl)->lvHasLdAddrOp = true;
        availCall->gtArgs
            .PushBack(this, NewCallArg::Primitive(gtNewLclAddrNode(resultLcl, 0)).WellKnown(WellKnownArg::RetBuffer));
        availCall->gtCallMoreFlags |= GTF_CALL_M_RETBUFFARG;
    }

    GenTree* awaitable = gtNewLclvNode(taskLcl, lvaGetActualType(taskLcl));
    availCall->gtArgs.PushBack(this, varTypeIsStruct(awaitable) ? NewCallArg::Struct(awaitable, awaitable->TypeGet(),
                                                                                     awaitable->GetLayout(this))
                                                                : NewCallArg::Primitive(awaitable));
    if (options != nullptr)
    {
        availCall->gtArgs.PushBack(this, NewCallArg::Primitive(options, TYP_INT));
    }

    unsigned readyLcl                   = lvaGrabTemp(false DEBUGARG("Await ready"));
    lvaGetDesc(readyLcl)->lvType        = TYP_INT;
    lvaGetDesc(readyLcl)->lvHasLdAddrOp = true;
    availCall->gtArgs
        .PushBack(this, NewCallArg::Primitive(gtNewLclAddrNode(readyLcl, 0)).WellKnown(WellKnownArg::AsyncReadyDef));

    for (CallArg& arg : awaitCall->gtArgs.Args())
    {
        WellKnownArg wka = arg.GetWellKnownArg();
        if ((wka == WellKnownArg::AsyncResumedDef) || (wka == WellKnownArg::AsyncResumedUse) ||
            (wka == WellKnownArg::AsyncExecutionContext) || (wka == WellKnownArg::AsyncSynchronizationContext))
        {
            availCall->gtArgs.PushBack(this, NewCallArg::Primitive(gtCloneExpr(arg.GetNode())).WellKnown(wka));
        }
    }

    const DebugInfo& debugInfo                 = awaitCall->GetAsyncInfo().CallAsyncDebugInfo;
    AsyncCallInfo*   availAsyncInfo            = new (this, CMK_Async) AsyncCallInfo();
    availAsyncInfo->CallAsyncDebugInfo         = debugInfo;
    availAsyncInfo->InlineFrameContextHandling = awaitCall->GetAsyncInfo().InlineFrameContextHandling;
    availAsyncInfo->IsTailAwait                = awaitCall->GetAsyncInfo().IsTailAwait;
    const bool isTransparent =
        eeIsIntrinsic(awaitCall->gtCallMethHnd) && (lookupNamedIntrinsic(awaitCall->gtCallMethHnd) ==
                                                    NI_System_Runtime_CompilerServices_AsyncHelpers_TransparentAwait);
    availAsyncInfo->ContinuationContextHandling = isTransparent
                                                      ? awaitCall->GetAsyncInfo().ContinuationContextHandling
                                                      : ContinuationContextHandling::ContinueOnCapturedContext;
    availCall->SetIsAsync(availAsyncInfo);
    gtUpdateNodeSideEffects(availCall);

    GenTree* callRoot = ((resultLcl != BAD_VAR_NUM) && !useRetBuf)
                            ? static_cast<GenTree*>(gtNewStoreLclVarNode(resultLcl, availCall))
                            : static_cast<GenTree*>(availCall);
    impAppendStmt(gtNewStmt(callRoot, debugInfo));

    GenTree* cond = gtNewOperNode(GT_NE, TYP_INT, gtNewLclvNode(readyLcl, TYP_INT), gtNewIconNode(0));
    cond->gtFlags |= GTF_RELOP_JMP_USED;
    GenTreeQmark* qmark = gtNewQmarkNode(TYP_VOID, cond, gtNewColonNode(TYP_VOID, gtNewNothingNode(), slowTree));
    qmark->SetEarlyExpandableQmark();
    qmark->SetThenNodeLikelihood(0);
    compQmarkUsed = true;
    optMethodFlags |= OMF_HAS_EARLY_QMARKS;
    impAppendStmt(gtNewStmt(qmark, debugInfo));

    if (retType != TYP_VOID)
    {
        impPushOnStack(gtNewLclvNode(resultLcl, lvaGetActualType(resultLcl)), makeTypeInfo(retCorType, retClsHnd));
    }

    impInlineRoot()->compHasAsyncResultAvailable = true;
    JITDUMP("Inserted import-time JIT_HELP_ASYNC_RESULT_AVAILABLE [%06u] in " FMT_BB "\n", dspTreeID(availCall),
            compCurBB->bbNum);
}

bool Compiler::impTryImportGuardedAwait(OPCODE                  opcode,
                                        CORINFO_RESOLVED_TOKEN* pResolvedToken,
                                        CORINFO_RESOLVED_TOKEN* pConstrainedResolvedToken,
                                        unsigned                prefixFlags,
                                        CORINFO_CALL_INFO*      callInfo,
                                        IL_OFFSET               opcodeOffs,
                                        const BYTE**            pCodeAddr,
                                        const BYTE*             codeEndp,
                                        var_types*              pCallTyp)
{
    NamedIntrinsic ni = lookupNamedIntrinsic(callInfo->hMethod);
    if ((ni != NI_System_Threading_Tasks_Task_ConfigureAwait) &&
        (ni != NI_System_Runtime_CompilerServices_AsyncHelpers_Await))
    {
        return false;
    }

    bool                   isConfigureAwait = (ni == NI_System_Threading_Tasks_Task_ConfigureAwait);
    CORINFO_RESOLVED_TOKEN awaitTok         = {};
    CORINFO_CALL_INFO      awaitCallInfo    = {};
    const BYTE*            awaitTokenAddr   = nullptr;
    IL_OFFSET              awaitOffs        = opcodeOffs;

    if (isConfigureAwait)
    {
        CORINFO_CLASS_HANDLE argCls;
        if ((callInfo->sig.numArgs != 1) ||
            (strip(info.compCompHnd->getArgType(&callInfo->sig, callInfo->sig.args, &argCls)) != CORINFO_TYPE_BOOL))
        {
            return false;
        }

        awaitTokenAddr = impMatchAwaitCall(*pCodeAddr + sizeof(mdToken), codeEndp, &awaitTok, &awaitOffs);
        if ((awaitTokenAddr == nullptr) || !impCheckOptimizeAwait(awaitOffs) || (stackState.esStackDepth < 2))
        {
            return false;
        }
    }
    else
    {
        if (!impCheckOptimizeAwait(awaitOffs) || (stackState.esStackDepth < 1))
        {
            return false;
        }
    }

    GenTree* optionsClone = nullptr;
    unsigned taskStackIdx = isConfigureAwait ? 1 : 0;
    if (isConfigureAwait)
    {
        GenTree* optNode = impStackTop(0).val;
        if (!optNode->OperIs(GT_LCL_VAR, GT_CNS_INT))
        {
            return false;
        }
        optionsClone = gtCloneExpr(optNode);
    }

    GenTree* taskNode = impStackTop(taskStackIdx).val;
    unsigned taskLcl  = BAD_VAR_NUM;
    if (isConfigureAwait && taskNode->OperIs(GT_LCL_ADDR) && (taskNode->AsLclFld()->GetLclOffs() == 0))
    {
        unsigned lclNum = taskNode->AsLclVarCommon()->GetLclNum();
        if (!varTypeIsStruct(lvaGetDesc(lclNum)))
        {
            return false;
        }
        taskLcl = lclNum;
    }
    else
    {
        if (!taskNode->TypeIs(TYP_REF, TYP_STRUCT))
        {
            return false;
        }
        if (!isConfigureAwait && varTypeIsStruct(taskNode))
        {
            CORINFO_CLASS_HANDLE taskCls;
            info.compCompHnd->getArgType(&callInfo->sig, callInfo->sig.args, &taskCls);
            const char* className = (taskCls == NO_CLASS_HANDLE) ? nullptr : getClassNameFromMetadata(taskCls, nullptr);
            if ((className == nullptr) ||
                ((strcmp(className, "ValueTask") != 0) && (strcmp(className, "ValueTask`1") != 0)))
            {
                return false;
            }
        }
        bool canPush =
            taskNode->OperIs(GT_LCL_VAR, GT_RET_EXPR) ||
            (taskNode->IsCall() && !taskNode->AsCall()->IsAsync() && (taskNode->AsCall()->gtCallType == CT_USER_FUNC));
        if (!canPush)
        {
            return false;
        }
        if (taskNode->OperIs(GT_LCL_VAR))
        {
            taskLcl = taskNode->AsLclVarCommon()->GetLclNum();
        }
    }

    if (isConfigureAwait)
    {
        eeGetCallInfo(&awaitTok, nullptr, CORINFO_CALLINFO_ALLOWINSTPARAM | CORINFO_CALLINFO_SECURITYCHECKS,
                      &awaitCallInfo);
    }

    // Spill non-local task expression to a temp so both the check and fallback share it.
    if (taskLcl == BAD_VAR_NUM)
    {
        taskLcl = lvaGrabTemp(false DEBUGARG("Await operand"));
        if (varTypeIsStruct(taskNode))
        {
            CORINFO_CLASS_HANDLE taskCls = taskNode->GetLayout(this)->GetClassHandle();
            lvaSetStruct(taskLcl, taskCls, false);
        }
        else
        {
            lvaGetDesc(taskLcl)->lvType = taskNode->TypeGet();
        }

        StackEntry optEntry;
        if (isConfigureAwait)
        {
            optEntry = impPopStack();
        }
        StackEntry taskEntry = impPopStack();
        impStoreToTemp(taskLcl, taskEntry.val, CHECK_SPILL_ALL);
        impPushOnStack(gtNewLclvNode(taskLcl, lvaGetActualType(taskLcl)), taskEntry.seTypeInfo);
        if (isConfigureAwait)
        {
            impPushOnStack(optEntry.val, optEntry.seTypeInfo);
        }
    }

    // Spill any expressions below the await arguments before recording beforeSlowStmt so
    // impImportCall does not emit stack spills inside the slow branch of the QMARK.
    unsigned numAwaitArgs = isConfigureAwait ? 2 : 1;
    if (stackState.esStackDepth > numAwaitArgs)
    {
        impSpillSideEffects(/* spillGlobEffects */ true,
                            stackState.esStackDepth - numAwaitArgs DEBUGARG("Guarded await"));
    }

    BasicBlock* startBB        = compCurBB;
    Statement*  beforeSlowStmt = impLastStmt;

    if (isConfigureAwait)
    {
        impImportCall(opcode, pResolvedToken, pConstrainedResolvedToken, nullptr, prefixFlags, callInfo, opcodeOffs);
        if (compDonotInline())
        {
            return true;
        }

        *pCallTyp = impImportCall(CEE_CALL, &awaitTok, nullptr, nullptr, 0, &awaitCallInfo, awaitOffs);
        if (compDonotInline())
        {
            return true;
        }

        *pCodeAddr = awaitTokenAddr;
    }
    else
    {
        *pCallTyp = impImportCall(opcode, pResolvedToken, pConstrainedResolvedToken, nullptr, prefixFlags, callInfo,
                                  opcodeOffs);
        if (compDonotInline())
        {
            return true;
        }
    }

    if (compCurBB != startBB)
    {
        return true;
    }

    CORINFO_CALL_INFO* effAwaitInfo = isConfigureAwait ? &awaitCallInfo : callInfo;
    GenTreeCall*       awaitCall    = nullptr;
    Statement*         firstSlow    = (beforeSlowStmt != nullptr) ? beforeSlowStmt->GetNextStmt() : impStmtList;
    for (Statement* s = firstSlow; s != nullptr; s = s->GetNextStmt())
    {
        GenTree* root = s->GetRootNode();
        if (root->IsCall() && root->AsCall()->IsAsync() && (root->AsCall()->gtCallMethHnd == effAwaitInfo->hMethod))
        {
            awaitCall = root->AsCall();
        }
    }
    if ((awaitCall == nullptr) && (JITtype2varType(effAwaitInfo->sig.retType) != TYP_VOID) &&
        (stackState.esStackDepth > 0) && impStackTop(0).val->IsCall() && impStackTop(0).val->AsCall()->IsAsync())
    {
        awaitCall = impStackTop(0).val->AsCall();
    }

    if (awaitCall == nullptr)
    {
        return true;
    }

    impWrapAwaitInResultCheck(beforeSlowStmt, taskLcl, optionsClone, awaitCall, effAwaitInfo->sig.retType,
                              effAwaitInfo->sig.retTypeClass);
    return true;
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
