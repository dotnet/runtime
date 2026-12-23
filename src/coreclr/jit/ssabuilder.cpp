// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "jitpch.h"
#include "ssaconfig.h"
#include "ssarenamestate.h"
#include "ssabuilder.h"

// =================================================================================
//                                      SSA
// =================================================================================

PhaseStatus Compiler::fgSsaBuild()
{
    // If this is not the first invocation, reset data structures for SSA.
    if (fgSsaPassesCompleted > 0)
    {
        fgResetForSsa(/* deepClean */ true);
    }

    SsaBuilder builder(this);
    builder.Build();
    fgSsaPassesCompleted++;
    fgSsaValid = true;
#ifdef DEBUG
    JitTestCheckSSA();
#endif // DEBUG

    return PhaseStatus::MODIFIED_EVERYTHING;
}

//------------------------------------------------------------------------
// fgResetForSsa: remove SSA artifacts
//
// Arguments:
//   deepClean - if true, remove all SSA artifacts, along with value numbers
//               (which are derived from SSA)
//               if false, just remove PHIs
//
// Notes:
//   deepCleaning is needed in order to rebuild SSA.
//
void Compiler::fgResetForSsa(bool deepClean)
{
    JITDUMP("Removing %s\n", deepClean ? "all SSA artifacts" : "PHI functions");

    if (deepClean)
    {
        for (unsigned i = 0; i < lvaCount; ++i)
        {
            lvaTable[i].lvPerSsaData.Reset();
        }
        lvMemoryPerSsaData.Reset();
        for (MemoryKind memoryKind : allMemoryKinds())
        {
            m_memorySsaMap[memoryKind] = nullptr;
        }

        if (m_outlinedCompositeSsaNums != nullptr)
        {
            m_outlinedCompositeSsaNums->Reset();
        }

        vnStore                    = nullptr;
        fgVNPassesCompleted        = 0;
        m_blockToEHPreds           = nullptr;
        m_dominancePreds           = nullptr;
        m_nodeToLoopMemoryBlockMap = nullptr;
    }

    for (BasicBlock* const blk : Blocks())
    {
        // Eliminate phis.
        for (MemoryKind memoryKind : allMemoryKinds())
        {
            blk->bbMemorySsaPhiFunc[memoryKind] = nullptr;
        }
        if (blk->firstStmt() != nullptr)
        {
            Statement* last = blk->lastStmt();
            blk->SetFirstStmt(blk->FirstNonPhiDef());
            if (blk->firstStmt() != nullptr)
            {
                blk->firstStmt()->SetPrevStmt(last);
            }
        }

        if (deepClean)
        {
            for (Statement* const stmt : blk->Statements())
            {
                for (GenTree* const tree : stmt->TreeList())
                {
                    if (tree->IsAnyLocal())
                    {
                        tree->AsLclVarCommon()->SetSsaNum(SsaConfig::RESERVED_SSA_NUM);
                    }
                    else if (tree->OperIs(GT_STORE_LCL_VARS))
                    {
                        GenTreeStoreLclVars* store = tree->AsStoreLclVars();
                        for (unsigned i = 0; i < store->gtCount; i++)
                        {
                            store->GetDestination(i).SsaNum = SsaConfig::RESERVED_SSA_NUM;
                        }
                    }

                    tree->ClearVN();
                }
            }
        }
    }
}

/**
 *  Constructor for the SSA builder.
 *
 *  @param pCompiler Current compiler instance.
 *
 *  @remarks Initializes the class and member pointers/objects that use constructors.
 */
SsaBuilder::SsaBuilder(Compiler* pCompiler)
    : m_compiler(pCompiler)
    , m_allocator(pCompiler->getAllocator(CMK_SSA))
    , m_renameStack(m_allocator, pCompiler->lvaCount)
    , m_memoryPhiCacheTokens(nullptr)
    , m_memoryPhiSsaNumStamps(nullptr)
    , m_memoryPhiSsaNumStampCapacity(0)
    , m_nextMemoryPhiCacheToken(0)
{
}

/**
 * Returns the phi GT_PHI node if the variable already has a phi node.
 *
 * @param block The block for which the existence of a phi node needs to be checked.
 * @param lclNum The lclNum for which the occurrence of a phi node needs to be checked.
 *
 * @return If there is a phi node for the lclNum, returns the GT_PHI tree, else NULL.
 */
static Statement* GetPhiNode(BasicBlock* block, unsigned lclNum)
{
    // Walk the statements for phi nodes.
    for (Statement* const stmt : block->Statements())
    {
        // A prefix of the statements of the block are phi definition nodes. If we complete processing
        // that prefix, exit.
        if (!stmt->IsPhiDefnStmt())
        {
            break;
        }

        GenTree* tree = stmt->GetRootNode();
        if (tree->AsLclVar()->GetLclNum() == lclNum)
        {
            return stmt;
        }
    }

    return nullptr;
}

//------------------------------------------------------------------------
// InsertPhi: Insert a new GT_PHI statement.
//
// Arguments:
//    block  - The block where to insert the statement
//    lclNum - The variable number
//
// Returns:
//   Inserted phi definition.
//
Statement* SsaBuilder::InsertPhi(Compiler* comp, BasicBlock* block, unsigned lclNum)
{
    var_types type = comp->lvaGetDesc(lclNum)->TypeGet();

    // PHIs and all the associated nodes do not generate any code so the costs are always 0
    GenTree* phi = new (comp, GT_PHI) GenTreePhi(type);
    phi->SetCosts(0, 0);
    GenTreeLclVar* store = comp->gtNewStoreLclVarNode(lclNum, phi);
    store->SetCosts(0, 0);
    store->gtType = type; // TODO-ASG-Cleanup: delete. This quirk avoided diffs from costing-induced tail dup.

    // Create the statement and chain everything in linear order - PHI, STORE_LCL_VAR.
    Statement* stmt = comp->gtNewStmt(store);
    stmt->SetTreeList(phi);
    phi->gtNext   = store;
    store->gtPrev = phi;

#ifdef DEBUG
    unsigned seqNum = 1;
    for (GenTree* const node : stmt->TreeList())
    {
        node->gtSeqNum = seqNum++;
    }
#endif // DEBUG

    comp->fgInsertStmtAtBeg(block, stmt);

    JITDUMP("Added PHI definition for V%02u at start of " FMT_BB ".\n", lclNum, block->bbNum);
    return stmt;
}

//------------------------------------------------------------------------
// AddPhiArg: Ensure an existing GT_PHI node contains an appropriate PhiArg
//    for an ssa def arriving via pred
//
// Arguments:
//    block  - The block that contains the statement
//    stmt   - The statement that contains the GT_PHI node
//    lclNum - The variable number
//    ssaNum - The SSA number
//    pred   - The predecessor block
//
void SsaBuilder::AddPhiArg(
    BasicBlock* block, Statement* stmt, GenTreePhi* phi, unsigned lclNum, unsigned ssaNum, BasicBlock* pred)
{
    // If there's already a phi arg for this pred, it had better have
    // matching ssaNum, unless this block is a handler entry.
    //
    const bool isHandlerEntry = m_compiler->bbIsHandlerBeg(block);

    for (GenTreePhi::Use& use : phi->Uses())
    {
        GenTreePhiArg* const phiArg = use.GetNode()->AsPhiArg();

        if (phiArg->gtPredBB == pred)
        {
            if (phiArg->GetSsaNum() == ssaNum)
            {
                // We already have this (pred, ssaNum) phiArg
                return;
            }

            // Add another ssaNum for this pred?
            // Should only be possible at handler entries.
            //
            noway_assert(isHandlerEntry);
        }
    }

    // Didn't find a match, add a new phi arg
    AddNewPhiArg(m_compiler, block, stmt, phi, lclNum, ssaNum, pred);
}

//------------------------------------------------------------------------
// AddNewPhiArg: Do the IR manipulations to add a new phi arg to a GenTreePhi
// node.
//
// Arguments:
//    comp   - Compiler instance
//    block  - Block containing the phi node
//    stmt   - The statement that contains the GT_PHI node
//    phi    - The phi node
//    lclNum - The local
//    ssaNum - SSA number of the phi arg
//    pred   - The predecessor block corresponding to the phi arg
//
void SsaBuilder::AddNewPhiArg(Compiler*   comp,
                              BasicBlock* block,
                              Statement*  stmt,
                              GenTreePhi* phi,
                              unsigned    lclNum,
                              unsigned    ssaNum,
                              BasicBlock* pred)
{
    var_types type = comp->lvaGetDesc(lclNum)->TypeGet();

    GenTree* phiArg = new (comp, GT_PHI_ARG) GenTreePhiArg(type, lclNum, ssaNum, pred);
    // Costs are not relevant for PHI args.
    phiArg->SetCosts(0, 0);
    // The argument order doesn't matter so just insert at the front of the list because
    // it's easier. It's also easier to insert in linear order since the first argument
    // will be first in linear order as well.
    phi->gtUses = new (comp, CMK_ASTNode) GenTreePhi::Use(phiArg, phi->gtUses);

    GenTree* head = stmt->GetTreeList();
    assert(head->OperIs(GT_PHI, GT_PHI_ARG));
    stmt->SetTreeList(phiArg);
    phiArg->gtNext = head;
    head->gtPrev   = phiArg;

    LclVarDsc* const    varDsc  = comp->lvaGetDesc(lclNum);
    LclSsaVarDsc* const ssaDesc = varDsc->GetPerSsaData(ssaNum);
    ssaDesc->AddPhiUse(block);

#ifdef DEBUG
    unsigned seqNum = 1;
    for (GenTree* const node : stmt->TreeList())
    {
        node->gtSeqNum = seqNum++;
    }
#endif // DEBUG

    DBG_SSA_JITDUMP("Added PHI arg u:%d for V%02u from " FMT_BB " in " FMT_BB ".\n", ssaNum, lclNum, pred->bbNum,
                    block->bbNum);
}

/**
 * Inserts phi functions at DF(b) for variables v that are live after the phi
 * insertion point i.e., v in live-in(b).
 *
 * To do so, the function computes liveness, dominance frontier and inserts a phi node,
 * if we have var v in def(b) and live-in(l) and l is in DF(b).
 */
void SsaBuilder::InsertPhiFunctions()
{
    JITDUMP("*************** In SsaBuilder::InsertPhiFunctions()\n");

    FlowGraphDfsTree* dfsTree   = m_compiler->m_dfsTree;
    BasicBlock**      postOrder = dfsTree->GetPostOrder();
    unsigned          count     = dfsTree->GetPostOrderCount();

    // Compute dominance frontier.
    m_compiler->m_domFrontiers = FlowGraphDominanceFrontiers::Build(m_compiler->m_domTree);
    EndPhase(PHASE_BUILD_SSA_DF);

    DBEXEC(m_compiler->verboseSsa, m_compiler->m_domTree->Dump());

    // Use the same IDF vector for all blocks to avoid unnecessary memory allocations
    BlkVector blockIDF(m_allocator);

    JITDUMP("Inserting phi functions:\n");

    // Reuse one tracked-local set across all source blocks and their iterated dominance frontiers.
    VARSET_TP phiVars = VarSetOps::MakeEmpty(m_compiler);

    for (unsigned i = 0; i < count; ++i)
    {
        BasicBlock* block = postOrder[i];
        DBG_SSA_JITDUMP("Considering dominance frontier of block " FMT_BB ":\n", block->bbNum);

        // Only blocks with definitions can require phis.
        // Cache the local-def test: it is also needed for every block in this IDF.
        const bool hasLocalDefs = !VarSetOps::IsEmpty(m_compiler, block->bbVarDef);
        if ((block->bbMemoryDef == emptyMemoryKindSet) && !hasLocalDefs)
        {
            continue;
        }

        blockIDF.clear();
        m_compiler->m_domFrontiers->ComputeIteratedDominanceFrontier(block, &blockIDF);

#ifdef DEBUG
        if (m_compiler->verboseSsa)
        {
            printf("IDF(" FMT_BB ") := {", block->bbNum);
            int index = 0;
            for (BasicBlock* f : blockIDF)
            {
                printf("%s" FMT_BB, (index++ == 0) ? "" : ",", f->bbNum);
            }
            printf("}\n");
        }
#endif

        if (blockIDF.empty())
        {
            continue;
        }

        for (BasicBlock* bbInDomFront : blockIDF)
        {
            DBG_SSA_JITDUMP("     Considering " FMT_BB " in dom frontier of " FMT_BB ":\n", bbInDomFront->bbNum,
                            block->bbNum);

            // Only scan the Phi prefix when this source block defines tracked locals.
            if (hasLocalDefs)
            {
                VarSetOps::ClearD(m_compiler, phiVars);

                // Phi definitions form a statement prefix. Record their tracked locals so we do not
                // repeatedly walk this prefix for each local defined in the source block.
                for (Statement* const phiStmt : bbInDomFront->Statements())
                {
                    if (!phiStmt->IsPhiDefnStmt())
                    {
                        break;
                    }

                    const unsigned phiLclNum = phiStmt->GetRootNode()->AsLclVar()->GetLclNum();
                    const unsigned phiIndex  = m_compiler->lvaGetDesc(phiLclNum)->lvVarIndex;
                    assert(m_compiler->lvaGetDesc(phiLclNum)->lvTracked);
                    VarSetOps::AddElemD(m_compiler, phiVars, phiIndex);
                }

                // For each local var number "lclNum" that "block" assigns to...
                VarSetOps::Iter defVars(m_compiler, block->bbVarDef);
                unsigned        varIndex = 0;
                while (defVars.NextElem(&varIndex))
                {
                    unsigned lclNum = m_compiler->lvaTrackedIndexToLclNum(varIndex);
                    DBG_SSA_JITDUMP("  Considering local var V%02u:\n", lclNum);

                    if (!m_compiler->lvaInSsa(lclNum))
                    {
                        DBG_SSA_JITDUMP("  Skipping because it is excluded.\n");
                        continue;
                    }

                    // Check if variable "lclNum" is live in the frontier block.
                    if (!VarSetOps::IsMember(m_compiler, bbInDomFront->bbLiveIn, varIndex))
                    {
                        continue;
                    }

                    // Check if we've already inserted a phi node.
                    if (!VarSetOps::IsMember(m_compiler, phiVars, varIndex))
                    {
                        // We have a variable i that is defined in block j and live at l, and l belongs to DF(j). So
                        // insert a phi node at l.
                        InsertPhi(m_compiler, bbInDomFront, lclNum);
                        VarSetOps::AddElemD(m_compiler, phiVars, varIndex);
                    }
                }
            }

            // Make memory phi definitions in the same frontier traversal.
            if (block->bbMemoryDef != emptyMemoryKindSet)
            {
                for (MemoryKind memoryKind : allMemoryKinds())
                {
                    if ((memoryKind == GcHeap) && m_compiler->byrefStatesMatchGcHeapStates)
                    {
                        // Share the PhiFunc with ByrefExposed.
                        assert(memoryKind > ByrefExposed);
                        bbInDomFront->bbMemorySsaPhiFunc[memoryKind] =
                            bbInDomFront->bbMemorySsaPhiFunc[ByrefExposed];
                        continue;
                    }

                    // Check if this memoryKind is defined in this block.
                    if ((block->bbMemoryDef & memoryKindSet(memoryKind)) == 0)
                    {
                        continue;
                    }

                    // Check if this memoryKind is live into the frontier block.
                    if ((bbInDomFront->bbMemoryLiveIn & memoryKindSet(memoryKind)) == 0)
                    {
                        continue;
                    }

                    // Check if we've already inserted a phi node.
                    if (bbInDomFront->bbMemorySsaPhiFunc[memoryKind] == nullptr)
                    {
                        JITDUMP("Inserting phi definition for %s at start of " FMT_BB ".\n",
                                memoryKindNames[memoryKind], bbInDomFront->bbNum);
                        bbInDomFront->bbMemorySsaPhiFunc[memoryKind] = BasicBlock::EmptyMemoryPhiDef;
                    }
                }
            }
        }
    }
    EndPhase(PHASE_BUILD_SSA_INSERT_PHIS);
}

//------------------------------------------------------------------------
// RenameDef: Rename a local or memory definition generated by a store/GT_CALL node.
//
// Arguments:
//    defNode - The store/GT_CALL node that generates the definition
//    block   - The basic block that contains `defNode`
//
void SsaBuilder::RenameDef(GenTree* defNode, BasicBlock* block)
{
    assert(defNode->OperIsStore() || defNode->OperIs(GT_CALL));

    bool     anyDefs       = false;
    GenTree* lastMemoryDef = nullptr;
    auto     visitDef      = [&](const auto& def) {
        anyDefs               = true;
        GenTree* localDefNode = def.GetDefNode();
        // This should have been marked as definition.
        assert((localDefNode->gtFlags & GTF_VAR_DEF) != 0);
        assert(def.IsEntire(m_compiler) || ((localDefNode->gtFlags & GTF_VAR_USEASG) != 0));

        unsigned   lclNum = def.GetLclNum();
        LclVarDsc* varDsc = m_compiler->lvaGetDesc(lclNum);

        if (m_compiler->lvaInSsa(lclNum))
        {
            def.SetSsaNum(m_compiler, RenamePushDef(defNode, block, lclNum, def.IsEntire(m_compiler)));
            assert(!varDsc->IsAddressExposed()); // Cannot define SSA memory.
        }
        else if (varDsc->IsAddressExposed() && (localDefNode != lastMemoryDef))
        {
            // Multiple definitions of address-exposed memory by one node share a memory SSA name.
            RenamePushLocalMemoryDef(localDefNode, block);
            lastMemoryDef = localDefNode;
        }

        return GenTree::VisitResult::Continue;
    };

    defNode->VisitLogicalLocalDefs(m_compiler, visitDef);

    if (!anyDefs)
    {
        if (defNode->OperIs(GT_CALL))
        {
            // If the current def is a call we either know the call is pure or else has arbitrary memory definitions,
            // the memory effect of the call is captured by the live out state from the block and doesn't need special
            // handling here. If we ever change liveness to more carefully model call effects (from interprecedural
            // information) we might need to revisit this.
            return;
        }

        RenamePushMemoryDef(defNode, block);
    }
}

//------------------------------------------------------------------------
// RenamePushDef: Create and push a new definition on the renaming stack.
//
// Arguments:
//    defNode   - The store node for the definition
//    block     - The block in which it occurs
//    lclNum    - Number of the local being defined
//    isFullDef - Whether the def is "entire"
//
// Return Value:
//    The pushed SSA number.
//
unsigned SsaBuilder::RenamePushDef(GenTree* defNode, BasicBlock* block, unsigned lclNum, bool isFullDef)
{
    // Promoted variables are not in SSA, only their fields are.
    assert(m_compiler->lvaInSsa(lclNum) && !m_compiler->lvaGetDesc(lclNum)->lvPromoted);

    LclVarDsc* const varDsc = m_compiler->lvaGetDesc(lclNum);
    // A multiple definition has individual SSA names, but no single scalar
    // expression defining each one. As with call-defined locals, optimizations
    // that follow a scalar defining tree must stop here; VN uses the byte slice.
    unsigned const ssaNum =
        varDsc->lvPerSsaData.AllocSsaNum(m_allocator, block,
                                         defNode->OperIsLocalStore() ? defNode->AsLclVarCommon() : nullptr);

    if (!isFullDef)
    {
        // This is a partial definition of a variable. The node records only the SSA number
        // of the def. The SSA number of the old definition (the "use" portion) will be
        // recorded in the SSA descriptor.
        LclSsaVarDsc* const ssaDesc   = varDsc->GetPerSsaData(ssaNum);
        unsigned const      useSsaNum = m_renameStack.Top(lclNum);
        ssaDesc->SetUseDefSsaNum(useSsaNum);

        LclSsaVarDsc* const useSsaDesc = varDsc->GetPerSsaData(useSsaNum);
        useSsaDesc->AddUse(block);
    }

    m_renameStack.Push(block, lclNum, ssaNum);

    // If necessary, add SSA name to the arg list of a phi def in any handlers for try
    // blocks that "block" is within. (But only do this for "real" definitions, not phis.)
    if (!defNode->IsPhiDefn() && block->HasPotentialEHSuccs(m_compiler))
    {
        AddDefToEHSuccessorPhis(block, lclNum, ssaNum);
    }

    return ssaNum;
}

//------------------------------------------------------------------------
// RenamePushLocalMemoryDef: Record an address-exposed local definition for EH.
//
// Arguments:
//    defNode - Node identifying the local definition
//    block   - Block containing the definition
//
void SsaBuilder::RenamePushLocalMemoryDef(GenTree* defNode, BasicBlock* block)
{
    if (((block->bbMemoryHavoc & memoryKindSet(GcHeap, ByrefExposed)) != 0) || !m_compiler->ehBlockHasExnFlowDsc(block))
    {
        return;
    }

    RenamePushMemoryDefForKind(defNode, block, ByrefExposed);
}

//------------------------------------------------------------------------
// RenamePushMemoryDef: Record a non-local memory modification for EH.
//
// Arguments:
//    defNode - Node modifying memory
//    block   - Block containing the modification
//
void SsaBuilder::RenamePushMemoryDef(GenTree* defNode, BasicBlock* block)
{
    assert(!defNode->OperIsAnyLocal());

    if (((block->bbMemoryHavoc & memoryKindSet(GcHeap)) != 0) || !m_compiler->ehBlockHasExnFlowDsc(block))
    {
        return;
    }

    bool     hasByrefHavoc = ((block->bbMemoryHavoc & memoryKindSet(ByrefExposed)) != 0);
    unsigned ssaNum        = SsaConfig::RESERVED_SSA_NUM;
    if (!hasByrefHavoc)
    {
        ssaNum = RenamePushMemoryDefForKind(defNode, block, ByrefExposed);
    }

    if (m_compiler->byrefStatesMatchGcHeapStates)
    {
        // GcHeap and ByrefExposed share the same stacks, SsaMap, and phis.
        assert(!hasByrefHavoc);
        assert(*m_compiler->GetMemorySsaMap(GcHeap)->LookupPointer(defNode) == ssaNum);
        assert(block->bbMemorySsaPhiFunc[GcHeap] == block->bbMemorySsaPhiFunc[ByrefExposed]);
    }
    else
    {
        RenamePushMemoryDefForKind(defNode, block, GcHeap);
    }
}

//------------------------------------------------------------------------
// RenamePushMemoryDefForKind: Allocate and record one memory SSA definition.
//
// Arguments:
//    defNode    - Node identifying the definition
//    block      - Block containing the definition
//    memoryKind - Memory state being defined
//
// Return Value:
//    The allocated memory SSA number.
//
unsigned SsaBuilder::RenamePushMemoryDefForKind(GenTree* defNode, BasicBlock* block, MemoryKind memoryKind)
{
    unsigned ssaNum = m_compiler->lvMemoryPerSsaData.AllocSsaNum(m_allocator);
    m_renameStack.PushMemory(memoryKind, block, ssaNum);
    m_compiler->GetMemorySsaMap(memoryKind)->Set(defNode, ssaNum);
#ifdef DEBUG
    if ((memoryKind == ByrefExposed) && m_compiler->verboseSsa)
    {
        printf("Node ");
        Compiler::printTreeID(defNode);
        printf(" (in try block) may define memory; ssa # = %d.\n", ssaNum);
    }
#endif // DEBUG

    AddMemoryDefToEHSuccessorPhis(memoryKind, block, ssaNum);
    return ssaNum;
}

//------------------------------------------------------------------------
// RenameLclUse: Rename a use of a local variable.
//
// Arguments:
//    lclNode - A GT_LCL_VAR or GT_LCL_FLD node that is not a definition
//      block - basic block containing the use
//
void SsaBuilder::RenameLclUse(GenTreeLclVarCommon* lclNode, BasicBlock* block)
{
    assert((lclNode->gtFlags & GTF_VAR_DEF) == 0);

    unsigned const   lclNum = lclNode->GetLclNum();
    LclVarDsc* const lclVar = m_compiler->lvaGetDesc(lclNum);
    unsigned         ssaNum;

    if (!m_compiler->lvaInSsa(lclNum))
    {
        ssaNum = SsaConfig::RESERVED_SSA_NUM;
    }
    else
    {
        // Promoted variables are not in SSA, only their fields are.
        assert(!lclVar->lvPromoted);
        ssaNum                      = m_renameStack.Top(lclNum);
        LclSsaVarDsc* const ssaDesc = lclVar->GetPerSsaData(ssaNum);
        ssaDesc->AddUse(block);
    }

    lclNode->SetSsaNum(ssaNum);
}

void SsaBuilder::AddDefToEHSuccessorPhis(BasicBlock* block, unsigned lclNum, unsigned ssaNum)
{
    assert(block->HasPotentialEHSuccs(m_compiler));
    assert(m_compiler->lvaTable[lclNum].lvTracked);

    DBG_SSA_JITDUMP("Definition of local V%02u/d:%d in block " FMT_BB
                    " has potential EH successors; adding as phi arg to EH successors\n",
                    lclNum, ssaNum, block->bbNum);

    unsigned lclIndex = m_compiler->lvaTable[lclNum].lvVarIndex;

    block->VisitEHSuccs(m_compiler, [=](BasicBlock* succ) {
        // Is "lclNum" live on entry to the handler?
        if (!VarSetOps::IsMember(m_compiler, succ->bbLiveIn, lclIndex))
        {
            return BasicBlockVisit::Continue;
        }

#ifdef DEBUG
        bool phiFound = false;
#endif
        // A prefix of blocks statements will be SSA definitions.  Search those for "lclNum".
        for (Statement* const stmt : succ->Statements())
        {
            // If the tree is not an SSA def, break out of the loop: we're done.
            if (!stmt->IsPhiDefnStmt())
            {
                break;
            }

            GenTreeLclVar* phiDef = stmt->GetRootNode()->AsLclVar();
            assert(phiDef->IsPhiDefn());

            if (phiDef->GetLclNum() == lclNum)
            {
                // It's the definition for the right local.  Add "ssaNum" to the RHS.
                AddPhiArg(succ, stmt, phiDef->Data()->AsPhi(), lclNum, ssaNum, block);
#ifdef DEBUG
                phiFound = true;
#endif
                break;
            }
        }

#ifdef DEBUG
        // If 'succ' is the handler of an unreachable try it is possible for
        // 'block' to dominate it, in which case we will not find any phi.
        // Tolerate this case.
        EHblkDsc* ehDsc = m_compiler->ehGetBlockHndDsc(succ);
        assert(phiFound || ((ehDsc != nullptr) && !m_compiler->m_dfsTree->Contains(ehDsc->ebdTryBeg)));
#endif

        return BasicBlockVisit::Continue;
    });
}

void SsaBuilder::AddMemoryDefToEHSuccessorPhis(MemoryKind memoryKind, BasicBlock* block, unsigned ssaNum)
{
    assert(block->HasPotentialEHSuccs(m_compiler));

    // Don't do anything for a compiler-inserted BBJ_CALLFINALLYRET that is a "leave helper".
    if (block->isBBCallFinallyPairTail())
    {
        return;
    }

    // Otherwise...
    DBG_SSA_JITDUMP("Definition of %s/d:%d in block " FMT_BB
                    " has potential EH successors; adding as phi arg to EH successors.\n",
                    memoryKindNames[memoryKind], ssaNum, block->bbNum);

    block->VisitEHSuccs(m_compiler, [=](BasicBlock* succ) {
        // Is memoryKind live on entry to the handler?
        if ((succ->bbMemoryLiveIn & memoryKindSet(memoryKind)) == 0)
        {
            return BasicBlockVisit::Continue;
        }

        // Add "ssaNum" to the phi args of memoryKind.
        BasicBlock::MemoryPhiArg*& handlerMemoryPhi = succ->bbMemorySsaPhiFunc[memoryKind];

#if DEBUG
        if (m_compiler->byrefStatesMatchGcHeapStates)
        {
            // When sharing phis for GcHeap and ByrefExposed, callers should ask to add phis
            // for ByrefExposed only.
            assert(memoryKind != GcHeap);
            if (memoryKind == ByrefExposed)
            {
                // The GcHeap and ByrefExposed phi funcs should always be in sync.
                assert(handlerMemoryPhi == succ->bbMemorySsaPhiFunc[GcHeap]);
            }
        }
#endif

        if (handlerMemoryPhi == BasicBlock::EmptyMemoryPhiDef)
        {
            handlerMemoryPhi = new (m_compiler) BasicBlock::MemoryPhiArg(ssaNum);
        }
        else
        {
#ifdef DEBUG
            BasicBlock::MemoryPhiArg* curArg = succ->bbMemorySsaPhiFunc[memoryKind];
            while (curArg != nullptr)
            {
                assert(curArg->GetSsaNum() != ssaNum);
                curArg = curArg->m_nextArg;
            }
#endif // DEBUG
            handlerMemoryPhi = new (m_compiler) BasicBlock::MemoryPhiArg(ssaNum, handlerMemoryPhi);
        }
        RecordMemoryPhiArg(succ, memoryKind, ssaNum);

        DBG_SSA_JITDUMP("   Added phi arg u:%d for %s to phi defn in handler block " FMT_BB ".\n", ssaNum,
                        memoryKindNames[memoryKind], succ->bbNum);

        if ((memoryKind == ByrefExposed) && m_compiler->byrefStatesMatchGcHeapStates)
        {
            // Share the phi between GcHeap and ByrefExposed.
            succ->bbMemorySsaPhiFunc[GcHeap] = handlerMemoryPhi;
        }

        return BasicBlockVisit::Continue;
    });
}

//------------------------------------------------------------------------
// BlockRenameVariables: Rename all definitions and uses within a block.
//
// Arguments:
//    block - The block
//
void SsaBuilder::BlockRenameVariables(BasicBlock* block)
{
    // First handle the incoming memory states.
    for (MemoryKind memoryKind : allMemoryKinds())
    {
        if ((memoryKind == GcHeap) && m_compiler->byrefStatesMatchGcHeapStates)
        {
            // ByrefExposed and GcHeap share any phi this block may have,
            assert(block->bbMemorySsaPhiFunc[memoryKind] == block->bbMemorySsaPhiFunc[ByrefExposed]);
            // so we will have already allocated a defnum for it if needed.
            assert(memoryKind > ByrefExposed);

            block->bbMemorySsaNumIn[memoryKind] = m_renameStack.TopMemory(ByrefExposed);
        }
        else
        {
            // Is there an Phi definition for memoryKind at the start of this block?
            if (block->bbMemorySsaPhiFunc[memoryKind] != nullptr)
            {
                unsigned ssaNum = m_compiler->lvMemoryPerSsaData.AllocSsaNum(m_allocator);
                m_renameStack.PushMemory(memoryKind, block, ssaNum);

                DBG_SSA_JITDUMP("Ssa # for %s phi on entry to " FMT_BB " is %d.\n", memoryKindNames[memoryKind],
                                block->bbNum, ssaNum);

                block->bbMemorySsaNumIn[memoryKind] = ssaNum;
            }
            else
            {
                block->bbMemorySsaNumIn[memoryKind] = m_renameStack.TopMemory(memoryKind);
            }
        }
    }

    // Walk the statements of the block and rename definitions and uses.
    for (Statement* const stmt : block->Statements())
    {
        for (GenTree* const tree : stmt->TreeList())
        {
            if (tree->OperIsStore() || tree->OperIs(GT_CALL))
            {
                RenameDef(tree, block);
            }
            // PHI_ARG nodes already have SSA numbers so we only need to check LCL_VAR and LCL_FLD nodes.
            else if (tree->OperIs(GT_LCL_VAR, GT_LCL_FLD))
            {
                RenameLclUse(tree->AsLclVarCommon(), block);
            }
        }
    }

    // Now handle the final memory states.
    for (MemoryKind memoryKind : allMemoryKinds())
    {
        MemoryKindSet memorySet = memoryKindSet(memoryKind);

        // If the block defines memory, allocate an SSA variable for the final memory state in the block.
        // (This may be redundant with the last SSA var explicitly created, but there's no harm in that.)
        if ((memoryKind == GcHeap) && m_compiler->byrefStatesMatchGcHeapStates)
        {
            // We've already allocated the SSA num and propagated it to shared phis, if needed,
            // when processing ByrefExposed.
            assert(memoryKind > ByrefExposed);
            assert(((block->bbMemoryDef & memorySet) != 0) ==
                   ((block->bbMemoryDef & memoryKindSet(ByrefExposed)) != 0));

            block->bbMemorySsaNumOut[memoryKind] = m_renameStack.TopMemory(ByrefExposed);
        }
        else
        {
            if ((block->bbMemoryDef & memorySet) != 0)
            {
                unsigned ssaNum = m_compiler->lvMemoryPerSsaData.AllocSsaNum(m_allocator);
                m_renameStack.PushMemory(memoryKind, block, ssaNum);
                if (block->HasPotentialEHSuccs(m_compiler))
                {
                    AddMemoryDefToEHSuccessorPhis(memoryKind, block, ssaNum);
                }

                block->bbMemorySsaNumOut[memoryKind] = ssaNum;
            }
            else
            {
                block->bbMemorySsaNumOut[memoryKind] = m_renameStack.TopMemory(memoryKind);
            }
        }

        DBG_SSA_JITDUMP("Ssa # for %s on entry to " FMT_BB " is %d; on exit is %d.\n", memoryKindNames[memoryKind],
                        block->bbNum, block->bbMemorySsaNumIn[memoryKind], block->bbMemorySsaNumOut[memoryKind]);
    }
}

//------------------------------------------------------------------------
// EnsureMemoryPhiSsaNumStamps: Grow the generation-stamp array to cover an SSA number.
//
void SsaBuilder::EnsureMemoryPhiSsaNumStamps(unsigned maxSsaNum)
{
    if (maxSsaNum < m_memoryPhiSsaNumStampCapacity)
    {
        return;
    }

    unsigned newCapacity = max(64u, m_memoryPhiSsaNumStampCapacity);
    while (newCapacity <= maxSsaNum)
    {
        newCapacity *= 2;
    }

    unsigned* newStamps = m_allocator.allocate<unsigned>(newCapacity);
    if (m_memoryPhiSsaNumStamps == nullptr)
    {
        memset(newStamps, 0, newCapacity * sizeof(unsigned));
    }
    else
    {
        memcpy(newStamps, m_memoryPhiSsaNumStamps, m_memoryPhiSsaNumStampCapacity * sizeof(unsigned));
        memset(newStamps + m_memoryPhiSsaNumStampCapacity, 0,
               (newCapacity - m_memoryPhiSsaNumStampCapacity) * sizeof(unsigned));
    }

    m_memoryPhiSsaNumStamps        = newStamps;
    m_memoryPhiSsaNumStampCapacity = newCapacity;
}

//------------------------------------------------------------------------
// RecordMemoryPhiArg: Keep an active adaptive membership cache in sync with a phi.
//
void SsaBuilder::RecordMemoryPhiArg(BasicBlock* block, MemoryKind memoryKind, unsigned ssaNum)
{
    if (m_memoryPhiCacheTokens == nullptr)
    {
        return;
    }

    const size_t cacheIndex = static_cast<size_t>(block->bbNum) * MemoryKindCount + memoryKind;
    const unsigned token   = m_memoryPhiCacheTokens[cacheIndex];
    if (token == 0)
    {
        return;
    }

    EnsureMemoryPhiSsaNumStamps(ssaNum);
    m_memoryPhiSsaNumStamps[ssaNum] = token;
}

//------------------------------------------------------------------------
// AddPhiArgsToSuccessors: Add GT_PHI_ARG nodes to the GT_PHI nodes within block's successors.
//
// Arguments:
//    block - The block
//
void SsaBuilder::AddPhiArgsToSuccessors(BasicBlock* block)
{
    block->VisitAllSuccs(m_compiler, [this, block](BasicBlock* succ) {
        // Walk the statements for phi nodes.
        for (Statement* const stmt : succ->Statements())
        {
            // A prefix of the statements of the block are phi definition nodes. If we complete
            // processing that prefix, exit.
            if (!stmt->IsPhiDefnStmt())
            {
                break;
            }

            GenTreeLclVar* store  = stmt->GetRootNode()->AsLclVar();
            GenTreePhi*    phi    = store->Data()->AsPhi();
            unsigned       lclNum = store->GetLclNum();
            unsigned       ssaNum = m_renameStack.Top(lclNum);

            AddPhiArg(succ, stmt, phi, lclNum, ssaNum, block);
        }

        // Now handle memory.
        for (MemoryKind memoryKind : allMemoryKinds())
        {
            BasicBlock::MemoryPhiArg*& succMemoryPhi = succ->bbMemorySsaPhiFunc[memoryKind];
            if (succMemoryPhi != nullptr)
            {
                if ((memoryKind == GcHeap) && m_compiler->byrefStatesMatchGcHeapStates)
                {
                    // We've already propagated the "out" number to the phi shared with
                    // ByrefExposed, but still need to update bbMemorySsaPhiFunc to be in sync
                    // between GcHeap and ByrefExposed.
                    assert(memoryKind > ByrefExposed);
                    assert(block->bbMemorySsaNumOut[memoryKind] == block->bbMemorySsaNumOut[ByrefExposed]);
                    assert((succ->bbMemorySsaPhiFunc[ByrefExposed] == succMemoryPhi) ||
                           (succ->bbMemorySsaPhiFunc[ByrefExposed]->m_nextArg ==
                            (succMemoryPhi == BasicBlock::EmptyMemoryPhiDef ? nullptr : succMemoryPhi)));
                    succMemoryPhi = succ->bbMemorySsaPhiFunc[ByrefExposed];

                    continue;
                }

                if (succMemoryPhi == BasicBlock::EmptyMemoryPhiDef)
                {
                    succMemoryPhi = new (m_compiler) BasicBlock::MemoryPhiArg(block->bbMemorySsaNumOut[memoryKind]);
                }
                else
                {
                    const unsigned ssaNum = block->bbMemorySsaNumOut[memoryKind];
                    const size_t cacheIndex = static_cast<size_t>(succ->bbNum) * MemoryKindCount + memoryKind;
                    unsigned token = (m_memoryPhiCacheTokens == nullptr) ? 0 : m_memoryPhiCacheTokens[cacheIndex];
                    bool found = false;

                    if (token != 0)
                    {
                        EnsureMemoryPhiSsaNumStamps(ssaNum);
                        found = (m_memoryPhiSsaNumStamps[ssaNum] == token);
                        if (!found)
                        {
                            m_memoryPhiSsaNumStamps[ssaNum] = token;
                        }
                    }
                    else
                    {
                        unsigned argCount = 0;
                        for (BasicBlock::MemoryPhiArg* curArg = succMemoryPhi; curArg != nullptr;
                             curArg = curArg->m_nextArg)
                        {
                            found = found || (curArg->m_ssaNum == ssaNum);
                            argCount++;
                        }

                        // Keep the allocation-free linear path for small phis. For larger phis,
                        // build one reusable generation-stamped membership set and retain it for
                        // the remainder of SSA renaming.
                        constexpr unsigned MemoryPhiCacheThreshold = 8;
                        if (argCount >= MemoryPhiCacheThreshold)
                        {
                            if (m_memoryPhiCacheTokens == nullptr)
                            {
                                const size_t cacheCount =
                                    (static_cast<size_t>(m_compiler->fgBBNumMax) + 1) * MemoryKindCount;
                                m_memoryPhiCacheTokens = m_allocator.allocate<unsigned>(cacheCount);
                                memset(m_memoryPhiCacheTokens, 0, cacheCount * sizeof(unsigned));
                            }

                            EnsureMemoryPhiSsaNumStamps(m_compiler->lvMemoryPerSsaData.GetCount());
                            token = ++m_nextMemoryPhiCacheToken;
                            assert(token != 0);
                            m_memoryPhiCacheTokens[cacheIndex] = token;

                            for (BasicBlock::MemoryPhiArg* curArg = succMemoryPhi; curArg != nullptr;
                                 curArg = curArg->m_nextArg)
                            {
                                m_memoryPhiSsaNumStamps[curArg->m_ssaNum] = token;
                            }

                            if (!found)
                            {
                                m_memoryPhiSsaNumStamps[ssaNum] = token;
                            }
                        }
                    }

                    if (!found)
                    {
                        succMemoryPhi = new (m_compiler) BasicBlock::MemoryPhiArg(ssaNum, succMemoryPhi);
                    }
                }
                DBG_SSA_JITDUMP("  Added phi arg for %s u:%d from " FMT_BB " in " FMT_BB ".\n",
                                memoryKindNames[memoryKind], block->bbMemorySsaNumOut[memoryKind], block->bbNum,
                                succ->bbNum);
            }
        }

        // If "succ" is the first block of a try block (and "block" is not also in that try block)
        // then we must look at the vars that have phi defs in the corresponding handler;
        // the current SSA name for such vars must be included as an argument to that phi.
        if (m_compiler->bbIsTryBeg(succ))
        {
            assert(succ->hasTryIndex());
            unsigned tryInd = succ->getTryIndex();

            while (tryInd != EHblkDsc::NO_ENCLOSING_INDEX)
            {
                // Check if the predecessor "block" is within the same try block.
                if (block->hasTryIndex())
                {
                    for (unsigned blockTryInd = block->getTryIndex(); blockTryInd != EHblkDsc::NO_ENCLOSING_INDEX;
                         blockTryInd          = m_compiler->ehGetEnclosingTryIndex(blockTryInd))
                    {
                        if (blockTryInd == tryInd)
                        {
                            // It is; don't execute the loop below.
                            tryInd = EHblkDsc::NO_ENCLOSING_INDEX;
                            break;
                        }
                    }

                    // The loop just above found that the predecessor "block" is within the same
                    // try block as "succ."  So we don't need to process this try, or any
                    // further outer try blocks here, since they would also contain both "succ"
                    // and "block".
                    if (tryInd == EHblkDsc::NO_ENCLOSING_INDEX)
                    {
                        break;
                    }
                }

                EHblkDsc* succTry = m_compiler->ehGetDsc(tryInd);
                // This is necessarily true on the first iteration, but not
                // necessarily on the second and subsequent.
                if (succTry->ebdTryBeg != succ)
                {
                    break;
                }

                if (succTry->HasFilter())
                {
                    AddPhiArgsToNewlyEnteredHandler(block, succ, succTry->ebdFilter);
                }

                AddPhiArgsToNewlyEnteredHandler(block, succ, succTry->ebdHndBeg);

                tryInd = succTry->ebdEnclosingTryIndex;
            }
        }

        return BasicBlockVisit::Continue;
    });
}

//------------------------------------------------------------------------
// AddPhiArgsToNewlyEnteredHandler: As part of entering a new try-region, add
// initial values of locals that are live into the handler.
//
// Arguments:
//    predEnterBlock - Predecessor of block in the new try region
//    enterBlock     - Block in the new try region
//    handlerStart   - Handler block of the new try region
//
void SsaBuilder::AddPhiArgsToNewlyEnteredHandler(BasicBlock* predEnterBlock,
                                                 BasicBlock* enterBlock,
                                                 BasicBlock* handlerStart)
{
    for (Statement* const stmt : handlerStart->Statements())
    {
        GenTree* tree = stmt->GetRootNode();

        // Check if the first n of the statements are phi nodes. If not, exit.
        if (!tree->IsPhiDefn())
        {
            break;
        }

        // If the variable is live-out of "blk", and is therefore live on entry to the try-block-start
        // "succ", then we make sure the current SSA name for the var is one of the args of the phi node.
        // If not, go on.
        const unsigned   lclNum    = tree->AsLclVar()->GetLclNum();
        const LclVarDsc* lclVarDsc = m_compiler->lvaGetDesc(lclNum);
        if (!lclVarDsc->lvTracked || !VarSetOps::IsMember(m_compiler, predEnterBlock->bbLiveOut, lclVarDsc->lvVarIndex))
        {
            continue;
        }

        GenTreePhi* phi    = tree->AsLclVar()->Data()->AsPhi();
        unsigned    ssaNum = m_renameStack.Top(lclNum);

        AddPhiArg(handlerStart, stmt, phi, lclNum, ssaNum, enterBlock);
    }

    // Now handle memory.
    for (MemoryKind memoryKind : allMemoryKinds())
    {
        BasicBlock::MemoryPhiArg*& handlerMemoryPhi = handlerStart->bbMemorySsaPhiFunc[memoryKind];
        if (handlerMemoryPhi != nullptr)
        {
            if ((memoryKind == GcHeap) && m_compiler->byrefStatesMatchGcHeapStates)
            {
                // We've already added the arg to the phi shared with ByrefExposed if needed,
                // but still need to update bbMemorySsaPhiFunc to stay in sync.
                assert(memoryKind > ByrefExposed);
                assert(predEnterBlock->bbMemorySsaNumOut[memoryKind] ==
                       predEnterBlock->bbMemorySsaNumOut[ByrefExposed]);
                assert(handlerStart->bbMemorySsaPhiFunc[ByrefExposed]->m_ssaNum ==
                       predEnterBlock->bbMemorySsaNumOut[memoryKind]);
                handlerMemoryPhi = handlerStart->bbMemorySsaPhiFunc[ByrefExposed];

                continue;
            }

            if (handlerMemoryPhi == BasicBlock::EmptyMemoryPhiDef)
            {
                handlerMemoryPhi =
                    new (m_compiler) BasicBlock::MemoryPhiArg(predEnterBlock->bbMemorySsaNumOut[memoryKind]);
            }
            else
            {
                // This path has a potential to introduce redundant phi args, due to multiple
                // preds of the same try-begin block having the same live-out memory def, and/or
                // due to nested try-begins each having preds with the same live-out memory def.
                // Avoid doing quadratic processing on handler phis, and instead live with the
                // occasional redundancy.
                handlerMemoryPhi = new (m_compiler)
                    BasicBlock::MemoryPhiArg(predEnterBlock->bbMemorySsaNumOut[memoryKind], handlerMemoryPhi);
            }
            RecordMemoryPhiArg(handlerStart, memoryKind, predEnterBlock->bbMemorySsaNumOut[memoryKind]);
            DBG_SSA_JITDUMP("  Added phi arg for %s u:%d from " FMT_BB " in " FMT_BB ".\n", memoryKindNames[memoryKind],
                            predEnterBlock->bbMemorySsaNumOut[memoryKind], predEnterBlock->bbNum, handlerStart->bbNum);
        }
    }
}

//------------------------------------------------------------------------
// RenameVariables: Rename all definitions and uses within the compiled method.
//
// Notes:
//    See Briggs, Cooper, Harvey and Simpson "Practical Improvements to the Construction
//    and Destruction of Static Single Assignment Form."
//
void SsaBuilder::RenameVariables()
{
    JITDUMP("*************** In SsaBuilder::RenameVariables()\n");

    m_compiler->Metrics.VarsInSsa = 0;
    // The first thing we do is treat parameters and must-init variables as if they have a
    // virtual definition before entry -- they start out at SSA name 1.
    for (unsigned trackedIndex = 0; trackedIndex < m_compiler->lvaTrackedCount; trackedIndex++)
    {
        const unsigned lclNum = m_compiler->lvaTrackedIndexToLclNum(trackedIndex);
        LclVarDsc* const varDsc = m_compiler->lvaGetDescByTrackedIndex(trackedIndex);
        if (!varDsc->lvInSsa)
        {
            continue;
        }

        m_compiler->Metrics.VarsInSsa++;

        assert(varDsc->lvTracked);

        if (varDsc->lvIsParam || m_compiler->info.compInitMem || varDsc->lvMustInit ||
            (varTypeIsGC(varDsc) && !varDsc->lvHasExplicitInit) ||
            VarSetOps::IsMember(m_compiler, m_compiler->fgFirstBB->bbLiveIn, varDsc->lvVarIndex))
        {
            unsigned ssaNum = varDsc->lvPerSsaData.AllocSsaNum(m_allocator);

            // In ValueNum we'd assume un-inited variables get FIRST_SSA_NUM.
            assert(ssaNum == SsaConfig::FIRST_SSA_NUM);

            m_renameStack.Push(m_compiler->fgFirstBB, lclNum, ssaNum);
        }
    }

    // In ValueNum we'd assume un-inited memory gets FIRST_SSA_NUM.
    // The memory is a parameter.  Use FIRST_SSA_NUM as first SSA name.
    unsigned initMemorySsaNum = m_compiler->lvMemoryPerSsaData.AllocSsaNum(m_allocator);
    assert(initMemorySsaNum == SsaConfig::FIRST_SSA_NUM);
    for (MemoryKind memoryKind : allMemoryKinds())
    {
        if ((memoryKind == GcHeap) && m_compiler->byrefStatesMatchGcHeapStates)
        {
            // GcHeap shares its stack with ByrefExposed; don't re-push.
            continue;
        }
        m_renameStack.PushMemory(memoryKind, m_compiler->fgFirstBB, initMemorySsaNum);
    }

    // Initialize the memory ssa numbers for unreachable blocks. ValueNum expects
    // memory ssa numbers to have some initial value.
    for (BasicBlock* const block : m_compiler->Blocks())
    {
        if (!m_compiler->m_dfsTree->Contains(block))
        {
            for (MemoryKind memoryKind : allMemoryKinds())
            {
                block->bbMemorySsaNumIn[memoryKind]  = initMemorySsaNum;
                block->bbMemorySsaNumOut[memoryKind] = initMemorySsaNum;
            }
        }
    }

    class SsaRenameDomTreeVisitor : public DomTreeVisitor<SsaRenameDomTreeVisitor>
    {
        SsaBuilder*     m_builder;
        SsaRenameState* m_renameStack;

    public:
        SsaRenameDomTreeVisitor(Compiler* compiler, SsaBuilder* builder, SsaRenameState* renameStack)
            : DomTreeVisitor(compiler)
            , m_builder(builder)
            , m_renameStack(renameStack)
        {
        }

        void PreOrderVisit(BasicBlock* block)
        {
            // TODO-Cleanup: Move these functions from SsaBuilder to this class.
            m_builder->BlockRenameVariables(block);
            m_builder->AddPhiArgsToSuccessors(block);
        }

        void PostOrderVisit(BasicBlock* block)
        {
            m_renameStack->PopBlockStacks(block);
        }
    };

    SsaRenameDomTreeVisitor visitor(m_compiler, this, &m_renameStack);
    visitor.WalkTree(m_compiler->m_domTree);
}

//------------------------------------------------------------------------
// Build: Build SSA form
//
// Notes:
//
// Sorts the graph topologically.
//   - Collects them in postOrder array.
//
// Identifies each block's immediate dominator.
//   - Computes this in bbIDom of each BasicBlock.
//
// Computes DOM tree relation.
//   - Computes domTree as block -> set of blocks.
//   - Computes pre/post order traversal of the DOM tree.
//
// Inserts phi nodes.
//   - Computes dominance frontier as block -> set of blocks.
//   - Allocates block use/def/livein/liveout and computes it.
//   - Inserts phi nodes with only rhs at the beginning of the blocks.
//
// Renames variables.
//   - Walks blocks in evaluation order and gives uses and defs names.
//   - Gives empty phi nodes their rhs arguments as they become known while renaming.
//
// @see "A simple, fast dominance algorithm" by Keith D. Cooper, Timothy J. Harvey, Ken Kennedy.
// @see Briggs, Cooper, Harvey and Simpson "Practical Improvements to the Construction
//      and Destruction of Static Single Assignment Form."
//
void SsaBuilder::Build()
{
    JITDUMP("*************** In SsaBuilder::Build()\n");

    // Compute liveness on the graph.
    m_compiler->fgSsaLiveness();
    EndPhase(PHASE_BUILD_SSA_LIVENESS);

    m_compiler->optRemoveRedundantZeroInits();
    EndPhase(PHASE_ZERO_INITS);

    // Mark all variables that will be tracked by SSA
    for (unsigned lclNum = 0; lclNum < m_compiler->lvaCount; lclNum++)
    {
        m_compiler->lvaTable[lclNum].lvInSsa = m_compiler->lvaGetDesc(lclNum)->lvTracked;
    }

    // Insert phi functions.
    InsertPhiFunctions();

    // Rename local variables and collect UD information for each ssa var.
    RenameVariables();
    EndPhase(PHASE_BUILD_SSA_RENAME);

    JITDUMPEXEC(m_compiler->DumpSsaSummary());
}

#ifdef DEBUG

//------------------------------------------------------------------------
// DumpSsaSummary: dump info about each SSA lifetime
//
void Compiler::DumpSsaSummary()
{
    for (unsigned lclNum = 0; lclNum < lvaCount; lclNum++)
    {
        LclVarDsc* const varDsc = lvaGetDesc(lclNum);

        if (!varDsc->lvInSsa)
        {
            continue;
        }

        const SsaDefArray<LclSsaVarDsc>& ssaDefs = varDsc->lvPerSsaData;
        unsigned const                   numDefs = ssaDefs.GetCount();

        if (numDefs == 0)
        {
            printf("V%02u: in SSA but no defs\n", lclNum);
        }
        else
        {
            for (unsigned i = 0; i < numDefs; i++)
            {
                // Dump BB00 for def with no block.
                //
                LclSsaVarDsc* const ssaVarDsc = ssaDefs.GetSsaDefByIndex(i);
                const unsigned      ssaNum    = ssaDefs.GetSsaNum(ssaVarDsc);
                BasicBlock* const   block     = ssaVarDsc->GetBlock();
                const unsigned      blockNum  = block != nullptr ? block->bbNum : 0;

                printf("V%02u.%u: defined in " FMT_BB " %u uses (%s)%s\n", lclNum, ssaNum, blockNum,
                       ssaVarDsc->GetNumUses(), ssaVarDsc->HasGlobalUse() ? "global" : "local",
                       ssaVarDsc->HasPhiUse() ? ", has phi uses" : "");
            }
        }
    }
}

// This method asserts that SSA name constraints specified are satisfied.
void Compiler::JitTestCheckSSA()
{
    struct SSAName
    {
        unsigned m_lvNum;
        unsigned m_ssaNum;

        static unsigned GetHashCode(SSAName ssaNm)
        {
            return ssaNm.m_lvNum << 16 | ssaNm.m_ssaNum;
        }

        static bool Equals(SSAName ssaNm1, SSAName ssaNm2)
        {
            return ssaNm1.m_lvNum == ssaNm2.m_lvNum && ssaNm1.m_ssaNum == ssaNm2.m_ssaNum;
        }
    };

    typedef JitHashTable<ssize_t, JitSmallPrimitiveKeyFuncs<ssize_t>, SSAName> LabelToSSANameMap;
    typedef JitHashTable<SSAName, SSAName, ssize_t>                            SSANameToLabelMap;

    // If we have no test data, early out.
    if (m_nodeTestData == nullptr)
    {
        return;
    }

    NodeToTestDataMap* testData = GetNodeTestData();

    // First we have to know which nodes in the tree are reachable.
    NodeToIntMap* reachable = FindReachableNodesInNodeTestData();

    LabelToSSANameMap* labelToSSA = new (getAllocatorDebugOnly()) LabelToSSANameMap(getAllocatorDebugOnly());
    SSANameToLabelMap* ssaToLabel = new (getAllocatorDebugOnly()) SSANameToLabelMap(getAllocatorDebugOnly());

    if (verbose)
    {
        printf("\nJit Testing: SSA names.\n");
    }
    for (GenTree* const node : NodeToTestDataMap::KeyIteration(testData))
    {
        TestLabelAndNum tlAndN;
        bool            nodeExists = testData->Lookup(node, &tlAndN);
        assert(nodeExists);
        if (tlAndN.m_tl == TL_SsaName)
        {
            if (!node->OperIs(GT_LCL_VAR))
            {
                printf("SSAName constraint put on non-lcl-var expression ");
                printTreeID(node);
                printf(" (of type %s).\n", varTypeName(node->TypeGet()));
                unreached();
            }
            GenTreeLclVarCommon* lcl = node->AsLclVarCommon();

            int dummy;
            if (!reachable->Lookup(lcl, &dummy))
            {
                printf("Node ");
                printTreeID(lcl);
                printf(" had a test constraint declared, but has become unreachable at the time the constraint is "
                       "tested.\n"
                       "(This is probably as a result of some optimization -- \n"
                       "you may need to modify the test case to defeat this opt.)\n");
                unreached();
            }

            if (verbose)
            {
                printf("  Node: ");
                printTreeID(lcl);
                printf(", SSA name = <%d, %d> -- SSA name class %d.\n", lcl->GetLclNum(), lcl->GetSsaNum(),
                       (int)tlAndN.m_num);
            }
            SSAName ssaNm;
            if (labelToSSA->Lookup(tlAndN.m_num, &ssaNm))
            {
                if (verbose)
                {
                    printf("      Already in hash tables.\n");
                }
                // The mapping(s) must be one-to-one: if the label has a mapping, then the ssaNm must, as well.
                ssize_t num2;
                bool    ssaExists = ssaToLabel->Lookup(ssaNm, &num2);
                assert(ssaExists);
                // And the mappings must be the same.
                if (tlAndN.m_num != num2)
                {
                    printf("Node: ");
                    printTreeID(lcl);
                    printf(", SSA name = <%d, %d> was declared in SSA name class %d,\n", lcl->GetLclNum(),
                           lcl->GetSsaNum(), (int)tlAndN.m_num);
                    printf(
                        "but this SSA name <%d,%d> has already been associated with a different SSA name class: %d.\n",
                        ssaNm.m_lvNum, ssaNm.m_ssaNum, (int)num2);
                    unreached();
                }
                // And the current node must be of the specified SSA family.
                if (!(lcl->GetLclNum() == ssaNm.m_lvNum && lcl->GetSsaNum() == ssaNm.m_ssaNum))
                {
                    printf("Node: ");
                    printTreeID(lcl);
                    printf(", SSA name = <%d, %d> was declared in SSA name class %d,\n", lcl->GetLclNum(),
                           lcl->GetSsaNum(), (int)tlAndN.m_num);
                    printf("but that name class was previously bound to a different SSA name: <%d,%d>.\n",
                           ssaNm.m_lvNum, ssaNm.m_ssaNum);
                    unreached();
                }
            }
            else
            {
                ssaNm.m_lvNum  = lcl->GetLclNum();
                ssaNm.m_ssaNum = lcl->GetSsaNum();
                ssize_t num;
                // The mapping(s) must be one-to-one: if the label has no mapping, then the ssaNm may not, either.
                if (ssaToLabel->Lookup(ssaNm, &num))
                {
                    printf("Node: ");
                    printTreeID(lcl);
                    printf(", SSA name = <%d, %d> was declared in SSA name class %d,\n", lcl->GetLclNum(),
                           lcl->GetSsaNum(), (int)tlAndN.m_num);
                    printf("but this SSA name has already been associated with a different name class: %d.\n",
                           (int)num);
                    unreached();
                }
                // Add to both mappings.
                labelToSSA->Set(tlAndN.m_num, ssaNm);
                ssaToLabel->Set(ssaNm, tlAndN.m_num);
                if (verbose)
                {
                    printf("      added to hash tables.\n");
                }
            }
        }
    }
}
#endif // DEBUG

//------------------------------------------------------------------------
// MarkLiveInBackwards: Given a use and its reaching definition, mark that
// local as live-in into all blocks on the path from the reaching definition to
// the use.
//
// Parameters:
//   lclNum      - The local
//   use         - The use
//   reachingDef - The reaching definition of the use
//
void IncrementalLiveInBuilder::MarkLiveInBackwards(unsigned              lclNum,
                                                   const UseDefLocation& use,
                                                   const UseDefLocation& reachingDef)
{
    if (use.Block == reachingDef.Block)
    {
        // No work to be done
        return;
    }

    if (!m_compiler->AddInsertedSsaLiveIn(use.Block, lclNum))
    {
        // We've already marked this block as live-in before -- no need to
        // repeat that work (everyone should agree on reaching defs)
        return;
    }

    m_queue.Reset();
    m_queue.Push(use.Block);

    while (!m_queue.Empty())
    {
        BasicBlock* block = m_queue.Pop();

        for (FlowEdge* edge = m_compiler->BlockPredsWithEH(block); edge != nullptr; edge = edge->getNextPredEdge())
        {
            BasicBlock* pred = edge->getSourceBlock();
            if (pred == reachingDef.Block)
            {
                continue;
            }

            if (m_compiler->AddInsertedSsaLiveIn(pred, lclNum))
            {
                m_queue.Push(pred);
            }
        }
    }
}

//------------------------------------------------------------------------
// FindOrCreateReachingDef: Given a use indicated by a block and potentially a
// statement and tree, find the reaching definition for it, potentially
// creating it if the reaching definition is a phi that has not been created
// yet.
//
// Parameters:
//   use - The use. The block must be non-null. The statement and tree can be
//         null, meaning that the use is happening after the last statement in the
//         block.
//
// Returns:
//   Location of a definition node that is the reaching def.
//
UseDefLocation IncrementalSsaBuilder::FindOrCreateReachingDef(const UseDefLocation& use)
{
    for (BasicBlock* dom = use.Block; dom != nullptr; dom = dom->bbIDom)
    {
        UseDefLocation reachingDef;
        if (BitVecOps::IsMember(&m_poTraits, m_defBlocks, dom->bbPostorderNum) &&
            FindReachingDefInBlock(use, dom, &reachingDef))
        {
            return reachingDef;
        }

        if (BitVecOps::IsMember(&m_poTraits, m_iteratedDominanceFrontiers, dom->bbPostorderNum))
        {
            Statement* phiDef = GetPhiNode(dom, m_lclNum);
            if (phiDef == nullptr)
            {
                phiDef = SsaBuilder::InsertPhi(m_compiler, dom, m_lclNum);

                LclVarDsc* dsc    = m_compiler->lvaGetDesc(m_lclNum);
                unsigned   ssaNum = dsc->lvPerSsaData.AllocSsaNum(m_compiler->getAllocator(CMK_SSA), dom,
                                                                  phiDef->GetRootNode()->AsLclVarCommon());
                phiDef->GetRootNode()->AsLclVar()->SetSsaNum(ssaNum);

                GenTreePhi* phi = phiDef->GetRootNode()->AsLclVar()->Data()->AsPhi();

                // The local is always live into blocks with phi defs.
                bool marked = m_compiler->AddInsertedSsaLiveIn(dom, m_lclNum);
                assert(marked);

                for (FlowEdge* predEdge = m_compiler->BlockPredsWithEH(dom); predEdge != nullptr;
                     predEdge           = predEdge->getNextPredEdge())
                {
                    BasicBlock* pred = predEdge->getSourceBlock();
                    if (!m_compiler->m_dfsTree->Contains(pred))
                    {
                        continue;
                    }

                    UseDefLocation phiArgUse         = UseDefLocation(pred, nullptr, nullptr);
                    UseDefLocation phiArgReachingDef = FindOrCreateReachingDef(phiArgUse);
                    SsaBuilder::AddNewPhiArg(m_compiler, dom, phiDef, phi, m_lclNum,
                                             phiArgReachingDef.Tree->GetSsaNum(), pred);

                    // The phi arg is modelled at the end of the pred block;
                    // mark liveness for it.
                    m_liveInBuilder.MarkLiveInBackwards(m_lclNum, phiArgUse, phiArgReachingDef);
                }

                m_compiler->fgValueNumberPhiDef(phiDef->GetRootNode()->AsLclVar(), dom);

                JITDUMP("  New phi def:\n");
                DISPSTMT(phiDef);
            }

            return UseDefLocation(dom, phiDef, phiDef->GetRootNode()->AsLclVar());
        }
    }

    assert(!"Found use without any def");
    unreached();
}

//------------------------------------------------------------------------
// FindReachingDefInBlock: Given a use, try to find a definition in the
// specified block.
//
// Parameters:
//   use   - The use. The block must be non-null. The statement and tree can be
//           null, meaning that the use is happening after the last statement in the
//           block.
//   block - The block to look for a definition in.
//   def   - [out] The found definition, if any.
//
// Returns:
//   True if a reaching definition was found in "block".
//
// Remarks:
//   If the use occurs in "block", then this function takes care to find the
//   latest definition before the use.
//
bool IncrementalSsaBuilder::FindReachingDefInBlock(const UseDefLocation& use, BasicBlock* block, UseDefLocation* def)
{
    Statement*     latestDefStmt = nullptr;
    GenTreeLclVar* latestTree    = nullptr;

    for (UseDefLocation& candidate : m_defs.BottomUpOrder())
    {
        if (candidate.Block != block)
        {
            continue;
        }

        if (candidate.Stmt == use.Stmt)
        {
            if (FindReachingDefInSameStatement(use, def))
            {
                return true;
            }

            continue;
        }

        if ((candidate.Block == use.Block) && (use.Stmt != nullptr) &&
            (m_compiler->gtLatestStatement(use.Stmt, candidate.Stmt) != use.Stmt))
        {
            // Def is after use
            continue;
        }

        if (candidate.Stmt == latestDefStmt)
        {
            latestTree = nullptr;
        }
        else if ((latestDefStmt == nullptr) ||
                 (m_compiler->gtLatestStatement(candidate.Stmt, latestDefStmt) == candidate.Stmt))
        {
            latestDefStmt = candidate.Stmt;
            latestTree    = candidate.Tree;
        }
    }

    if (latestDefStmt == nullptr)
    {
        return false;
    }

    if (latestTree == nullptr)
    {
        for (GenTree* tree : latestDefStmt->TreeList())
        {
            if (tree->OperIs(GT_STORE_LCL_VAR) && (tree->AsLclVar()->GetLclNum() == m_lclNum))
            {
                latestTree = tree->AsLclVar();
            }
        }

        assert(latestTree != nullptr);
    }

    *def = UseDefLocation(use.Block, latestDefStmt, latestTree);
    return true;
}

//------------------------------------------------------------------------
// FindReachingDefInSameStatement: Given a use, try to find a definition within
// the same statement as that use.
//
// Parameters:
//   use   - The use.
//   def   - [out] The found definition, if any.
//
// Returns:
//   True if a reaching definition was found in the same statement as the use.
//
bool IncrementalSsaBuilder::FindReachingDefInSameStatement(const UseDefLocation& use, UseDefLocation* def)
{
    for (GenTree* tree = use.Tree->gtPrev; tree != nullptr; tree = tree->gtPrev)
    {
        if (tree->OperIs(GT_STORE_LCL_VAR) && (tree->AsLclVar()->GetLclNum() == m_lclNum))
        {
            *def = UseDefLocation(use.Block, use.Stmt, tree->AsLclVar());
            return true;
        }
    }

    return false;
}

//------------------------------------------------------------------------
// InsertDef: Record a definition.
//
// Parameters:
//   def - The location of the definition
//
void IncrementalSsaBuilder::InsertDef(const UseDefLocation& def)
{
    assert(!m_finalizedDefs);
    m_defs.Push(def);
}

//------------------------------------------------------------------------
// FinalizeDefs:
//   Finalize information about defs after all definitions for the local have
//   been added with "InsertDef".
//
// Returns:
//   True if the local can be inserted into SSA (in which case calling
//   InsertUse is allowed).
//
bool IncrementalSsaBuilder::FinalizeDefs()
{
    assert(!m_finalizedDefs);

#ifdef DEBUG
    if (m_compiler->verbose)
    {
        printf("Finalizing defs for SSA insertion of V%02u\n", m_lclNum);
        printf("  %d defs:", m_defs.Height());
        for (const UseDefLocation& def : m_defs.BottomUpOrder())
        {
            printf(" [%06u]", Compiler::dspTreeID(def.Tree));
        }
        printf("\n");
    }
#endif

    LclVarDsc* dsc = m_compiler->lvaGetDesc(m_lclNum);

    if (m_defs.Height() == 1)
    {
        // Single-def case, no need to compute flow graph annotations
        JITDUMP("  Single-def local; putting into SSA directly\n");

        UseDefLocation& def = m_defs.BottomRef(0);

        unsigned ssaNum = dsc->lvPerSsaData.AllocSsaNum(m_compiler->getAllocator(CMK_SSA), def.Block, def.Tree);
        def.Tree->SetSsaNum(ssaNum);
        JITDUMP("  [%06u] d:%u\n", Compiler::dspTreeID(def.Tree), ssaNum);
        dsc->lvInSsa                         = true;
        dsc->GetPerSsaData(ssaNum)->m_vnPair = m_compiler->vnStore->VNPNormalPair(def.Tree->Data()->gtVNPair);
        INDEBUG(m_finalizedDefs = true);
        return true;
    }

    if (m_compiler->m_dfsTree == nullptr)
    {
        m_compiler->m_dfsTree = m_compiler->fgComputeDfs();
    }

    if (m_compiler->m_domTree == nullptr)
    {
        m_compiler->m_domTree = FlowGraphDominatorTree::Build(m_compiler->m_dfsTree);
    }

    if (m_compiler->m_domFrontiers == nullptr)
    {
        m_compiler->m_domFrontiers = FlowGraphDominanceFrontiers::Build(m_compiler->m_domTree);
    }

    m_poTraits                   = BitVecTraits(m_compiler->m_dfsTree->PostOrderTraits());
    m_defBlocks                  = BitVecOps::MakeEmpty(&m_poTraits);
    m_iteratedDominanceFrontiers = BitVecOps::MakeEmpty(&m_poTraits);

    // Compute iterated dominance frontiers of all real definitions. These are
    // the blocks that unpruned phi definitions would be inserted into. We
    // insert the phis lazily to end up with pruned SSA, but we still need to
    // know which blocks are candidates for phis.
    BlkVector idf(m_compiler->getAllocator(CMK_SSA));

    for (UseDefLocation& def : m_defs.BottomUpOrder())
    {
        BasicBlock* block = def.Block;
        if (!m_compiler->m_dfsTree->Contains(block))
        {
            // Unreachable uses do not perform reaching-definition searches, so these
            // definitions cannot contribute to the lazily constructed reachable SSA graph.
            continue;
        }

        const unsigned postorderNum = block->bbPostorderNum;
        if (BitVecOps::IsMember(&m_poTraits, m_defBlocks, postorderNum))
        {
            // Multiple definitions in one block share the same dominance frontier.
            continue;
        }
        BitVecOps::AddElemD(&m_poTraits, m_defBlocks, postorderNum);

        idf.clear();
        m_compiler->m_domFrontiers->ComputeIteratedDominanceFrontier(block, &idf);

        for (BasicBlock* idfBlock : idf)
        {
            BitVecOps::AddElemD(&m_poTraits, m_iteratedDominanceFrontiers, idfBlock->bbPostorderNum);
        }
    }

    // The IDF gives a bound on the potential recursion depth of
    // FindOrCreateReachingDef. Limit this to a value we know won't stack
    // overflow.
    if (BitVecOps::Count(&m_poTraits, m_iteratedDominanceFrontiers) > 100)
    {
        return false;
    }

    // Alloc SSA numbers for all real definitions.
    for (UseDefLocation& def : m_defs.BottomUpOrder())
    {
        unsigned ssaNum = dsc->lvPerSsaData.AllocSsaNum(m_compiler->getAllocator(CMK_SSA), def.Block, def.Tree);
        def.Tree->SetSsaNum(ssaNum);
        LclSsaVarDsc* ssaDsc = dsc->GetPerSsaData(ssaNum);
        ssaDsc->m_vnPair     = m_compiler->vnStore->VNPNormalPair(def.Tree->Data()->gtVNPair);
        JITDUMP("  [%06u] d:%u\n", Compiler::dspTreeID(def.Tree), ssaNum);
    }

    dsc->lvInSsa = true;
    INDEBUG(m_finalizedDefs = true);
    return true;
}

//------------------------------------------------------------------------
// InsertUse:
//   Insert a use into SSA.
//
// Parameters:
//   use - Location of the use
//
// Remarks:
//   All uses are required to never read an uninitialized value of the local.
//   That is, this function requires that all paths through the function go
//   through one of the defs in "defs" before any use in "uses" for uses that
//   are statically reachable.
//
void IncrementalSsaBuilder::InsertUse(const UseDefLocation& use)
{
    assert(m_finalizedDefs);

    JITDUMP("Inserting use [%06u] into SSA\n", Compiler::dspTreeID(use.Tree));

    UseDefLocation reachingDef;
    if (m_defs.Height() == 1)
    {
        reachingDef = m_defs.BottomRef(0);
    }
    else
    {
        if (!m_compiler->m_dfsTree->Contains(use.Block))
        {
            reachingDef = m_defs.Bottom(0);
            JITDUMP("  Use is in unreachable block " FMT_BB ", using first def [%06u] in " FMT_BB "\n",
                    use.Block->bbNum, Compiler::dspTreeID(reachingDef.Tree), reachingDef.Block->bbNum);
        }
        else
        {
            reachingDef = FindOrCreateReachingDef(use);
        }
    }

    JITDUMP("  Reaching def is [%06u] d:%d\n", Compiler::dspTreeID(reachingDef.Tree), reachingDef.Tree->GetSsaNum());

    use.Tree->SetSsaNum(reachingDef.Tree->GetSsaNum());
    m_liveInBuilder.MarkLiveInBackwards(m_lclNum, use, reachingDef);

    LclVarDsc* dsc = m_compiler->lvaGetDesc(m_lclNum);
    dsc->GetPerSsaData(reachingDef.Tree->GetSsaNum())->AddUse(use.Block);
}
