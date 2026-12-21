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
    // OptRepeat resets annotations between iterations.
    assert(fgSsaPassesCompleted == 0);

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
//               if false, just remove parameters and arguments
//
// Notes:
//   OptRepeat requests a deep clean between iterations.
//
void Compiler::fgResetForSsa(bool deepClean)
{
    JITDUMP("Removing %s\n", deepClean ? "all SSA artifacts" : "block parameters");

    if (deepClean)
    {
        for (unsigned i = 0; i < lvaCount; ++i)
        {
            lvaTable[i].lvPerSsaData.Reset();
        }
        lvMemoryPerSsaData.Reset();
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
        // Eliminate the arguments along with their parameter declarations.
        for (FlowEdge* const edge : blk->PredEdges())
        {
            edge->ClearArguments();
        }

        blk->bbMemoryEntryDef = emptyMemoryKindSet;
        if (!deepClean)
        {
            if (blk->bbParams.Head != nullptr)
            {
                fgClearBlockParameters(blk);
            }
            continue;
        }

        // The per-local SSA arrays were reset above.
        blk->bbParams.Head = nullptr;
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
{
}

//------------------------------------------------------------------------
// fgClearBlockParameters: Detach a block's parameter definitions. The
// caller removes the edges or clears their arguments separately.
//
void Compiler::fgClearBlockParameters(BasicBlock* block)
{
    for (BlockParameter* param : block->bbParams)
    {
        LclSsaVarDsc* const def = lvaGetDesc(param->LclNum)->GetPerSsaData(param->SsaNum);
        assert(def->GetParameter() == param);
        def->SetDefNode(nullptr);
    }
    block->bbParams.Head = nullptr;
}

//------------------------------------------------------------------------
// fgRetireSsaDef: Detach a store that no longer defines its SSA name.
// Keep the descriptor and VN for existing VN references. The caller must
// either remove or forward all uses of the old definition.
//
void Compiler::fgRetireSsaDef(GenTreeLclVarCommon* store)
{
    assert(store->OperIsLocalStore());
    store->VisitLogicalLocalDefs(this, [=](const auto& local) {
        unsigned const ssaNum = local.GetSsaNum(this);
        if (ssaNum != SsaConfig::RESERVED_SSA_NUM)
        {
            LclSsaVarDsc* const def = lvaGetDesc(local.GetLclNum())->GetPerSsaData(ssaNum);
            assert(def->GetDefNode() == store);
            def->SetDefNode(nullptr);
            def->SetUseDefSsaNum(SsaConfig::RESERVED_SSA_NUM);
        }
        return GenTree::VisitResult::Continue;
    });
}

//------------------------------------------------------------------------
// fgRemoveBlockParameter: Remove a dead local parameter, if present, and
// its incoming arguments. The caller must also remove all remaining uses.
//
void Compiler::fgRemoveBlockParameter(BasicBlock* block, unsigned lclNum)
{
    assert(fgSsaValid);
    for (BlockParameter** link = &block->bbParams.Head; *link != nullptr; link = &(*link)->Next)
    {
        BlockParameter* const param = *link;
        if (param->LclNum == lclNum)
        {
            for (FlowEdge* const edge : block->PredEdges())
            {
                edge->RemoveArgument(param);
            }
            lvaGetDesc(lclNum)->GetPerSsaData(param->SsaNum)->SetDefNode(nullptr);
            *link = param->Next;
            break;
        }
    }
}

//------------------------------------------------------------------------
// Lookup: Return the replacement name or RESERVED_SSA_NUM if unchanged.
//
unsigned SsaDefReplacements::Lookup(unsigned lclNum, unsigned ssaNum)
{
    unsigned result;
    return m_names.TryGetValue(m_compiler->lvaGetDesc(lclNum)->GetPerSsaData(ssaNum), &result)
               ? result
               : SsaConfig::RESERVED_SSA_NUM;
}

//------------------------------------------------------------------------
// Remove: Retire a store known to leave the local's value unchanged.
// Process in definition order so a chain collapses to its surviving name.
//
void SsaDefReplacements::Remove(GenTreeLclVarCommon* store, unsigned previous)
{
    if (m_compiler->fgSsaValid)
    {
        // An incrementally inserted parameter can be newer than its uses.
        assert((previous < store->GetSsaNum()) ||
               (m_compiler->lvaGetDesc(store)->GetPerSsaData(previous)->GetParameter() != nullptr));
        unsigned const      prior = Lookup(store->GetLclNum(), previous);
        LclSsaVarDsc* const def   = m_compiler->lvaGetDesc(store)->GetPerSsaData(store->GetSsaNum());
        m_names.AddOrUpdate(def, prior == SsaConfig::RESERVED_SSA_NUM ? previous : prior);
    }
    m_compiler->fgRetireSsaDef(store);
}

//------------------------------------------------------------------------
// Apply: Rewrite local reads, implicit reads in partial definitions and
// incoming block arguments. Existing use counts may overestimate.
//
void SsaDefReplacements::Apply()
{
    if (m_names.Count() == 0)
    {
        return;
    }

    assert(m_compiler->fgSsaValid);
    for (BasicBlock* const block : m_compiler->Blocks())
    {
        for (BlockParameter* phi : block->bbParams)
        {
            for (FlowEdge* const edge : block->PredEdges())
            {
                const SsaArgument* const arg = edge->Argument(phi);
                if (arg == nullptr)
                {
                    continue;
                }
                unsigned const num = Lookup(phi->LclNum, arg->ssaNum);
                if (num != SsaConfig::RESERVED_SSA_NUM)
                {
                    edge->ReplaceArgument(m_compiler, phi, num);
                }
            }
        }

        for (Statement* const stmt : block->Statements())
        {
            for (GenTree* const tree : stmt->TreeList())
            {
                if (tree->OperIs(GT_LCL_VAR, GT_LCL_FLD) && tree->AsLclVarCommon()->HasSsaName())
                {
                    GenTreeLclVarCommon* const use = tree->AsLclVarCommon();
                    unsigned const             num = Lookup(use->GetLclNum(), use->GetSsaNum());
                    if (num != SsaConfig::RESERVED_SSA_NUM)
                    {
                        use->SetSsaNum(num);
                        m_compiler->lvaGetDesc(use)->GetPerSsaData(num)->AddUse(block);
                    }
                }
            }
        }

        // Normal inputs to a finally are kept separately from ordinary phis.
        ArrayStack<Compiler::HandlerEntryDef>* defs;
        if ((m_compiler->m_handlerEntryDefs != nullptr) && block->hasHndIndex() &&
            m_compiler->m_handlerEntryDefs->Lookup(block, &defs))
        {
            for (Compiler::HandlerEntryDef& def : defs->BottomUpOrder())
            {
                if (def.normalInputs != nullptr)
                {
                    for (Compiler::HandlerEntryInput& input : def.normalInputs->BottomUpOrder())
                    {
                        unsigned const num = Lookup(def.lclNum, input.ssaNum);
                        if (num != SsaConfig::RESERVED_SSA_NUM)
                        {
                            input.ssaNum = num;
                            m_compiler->lvaGetDesc(def.lclNum)->GetPerSsaData(num)->AddPhiUse(block);
                        }
                    }
                }
            }
        }
    }

    // Partial definitions store their input name in the SSA descriptor.
    for (unsigned lclNum = 0; lclNum < m_compiler->lvaCount; lclNum++)
    {
        LclVarDsc* const var = m_compiler->lvaGetDesc(lclNum);
        for (unsigned i = 0; i < var->lvPerSsaData.GetCount(); i++)
        {
            LclSsaVarDsc* const def = var->lvPerSsaData.GetSsaDefByIndex(i);
            if (def->GetUseDefSsaNum() != SsaConfig::RESERVED_SSA_NUM)
            {
                unsigned const num = Lookup(lclNum, def->GetUseDefSsaNum());
                if (num != SsaConfig::RESERVED_SSA_NUM)
                {
                    def->SetUseDefSsaNum(num);
                    var->GetPerSsaData(num)->AddUse(def->GetBlock());
                }
            }
        }
    }
}

//------------------------------------------------------------------------
// bbIsFinallyEntry: Is this the entry to a finally handler?
//
// Normal callfinally inputs may refine a finally entry definition when the
// exceptional state can be proved to have the same value.
//
bool Compiler::bbIsFinallyEntry(BasicBlock* block)
{
    if (!bbIsHandlerBeg(block))
    {
        return false;
    }

    EHblkDsc* const dsc = ehGetBlockHndDsc(block);
    return (dsc != nullptr) && dsc->HasFinallyHandler() && (block == dsc->ebdHndBeg);
}

//------------------------------------------------------------------------
// fgIsHandlerEntryDef: Is this SSA name an explicitly recorded handler entry?
//
// A missing defining node alone is insufficient: calls can also define locals
// without providing a scalar defining tree.
//
bool Compiler::fgIsHandlerEntryDef(BasicBlock* block, unsigned lclNum, unsigned ssaNum)
{
    if ((block == nullptr) || !block->hasHndIndex() || (m_handlerEntryDefs == nullptr))
    {
        return false;
    }

    ArrayStack<HandlerEntryDef>* defs;
    if (m_handlerEntryDefs->Lookup(block, &defs))
    {
        for (int i = 0; i < defs->Height(); i++)
        {
            const HandlerEntryDef& def = defs->BottomRef(i);
            if ((def.lclNum == lclNum) && (def.ssaNum == ssaNum))
            {
                return true;
            }
        }
    }

    return false;
}

//------------------------------------------------------------------------
// ehOutermostRegionIndex: Walk a clause's enclosing regions to the root of
// its lexical EH nest.
//
// Arguments:
//    regionIndex - Any clause index within the nest
//
// Returns:
//   The outermost clause index of the nest.
//
unsigned Compiler::ehOutermostRegionIndex(unsigned regionIndex)
{
    while (true)
    {
        bool           inTryRegion;
        unsigned const enclosing = ehGetEnclosingRegionIndex(regionIndex, &inTryRegion);
        if (enclosing == EHblkDsc::NO_ENCLOSING_INDEX)
        {
            return regionIndex;
        }
        regionIndex = enclosing;
    }
}

//------------------------------------------------------------------------
// ehNestHasDef: Is the variable defined anywhere in the EH nest containing
// this handler entry?
//
// Arguments:
//    handlerBeg - The handler entry block
//    varIndex   - Tracked index of the variable
//
// Returns:
//   True when the nest contains a def. Exceptional states observable at the
//   handler entry can then differ from the states on the normal edges.
//
bool Compiler::ehNestHasDef(BasicBlock* handlerBeg, unsigned varIndex)
{
    assert(m_ehNestDefVars != nullptr);
    unsigned const root = ehOutermostRegionIndex(handlerBeg->getHndIndex());
    return VarSetOps::IsMember(this, m_ehNestDefVars[root], varIndex);
}

//------------------------------------------------------------------------
// ehBlockInNest: Does this block belong to the EH nest with the given root?
//
// Arguments:
//    block     - The block to check
//    rootIndex - The nest's outermost clause index
//
// Returns:
//   True when the block's EH regions reach the root.
//
bool Compiler::ehBlockInNest(BasicBlock* block, unsigned rootIndex)
{
    unsigned clause;
    if (block->hasHndIndex())
    {
        clause = block->getHndIndex();
    }
    else if (block->hasTryIndex())
    {
        clause = block->getTryIndex();
    }
    else
    {
        return false;
    }

    return ehOutermostRegionIndex(clause) == rootIndex;
}

//------------------------------------------------------------------------
// EnsureHandlerEntryDef: Find or declare an opaque handler definition.
// Initial renaming or the incremental builder will allocate its SSA name.
//
static Compiler::HandlerEntryDef& EnsureHandlerEntryDef(Compiler* comp, BasicBlock* block, unsigned lclNum)
{
    assert(comp->bbIsHandlerBeg(block));
    CompAllocator alloc = comp->getAllocator(CMK_SSA);
    if (comp->m_handlerEntryDefs == nullptr)
    {
        comp->m_handlerEntryDefs = new (alloc) Compiler::HandlerEntryDefsMap(alloc);
    }

    ArrayStack<Compiler::HandlerEntryDef>* defs;
    if (!comp->m_handlerEntryDefs->Lookup(block, &defs))
    {
        defs = new (alloc) ArrayStack<Compiler::HandlerEntryDef>(alloc);
        comp->m_handlerEntryDefs->Set(block, defs);
    }
    for (Compiler::HandlerEntryDef& def : defs->BottomUpOrder())
    {
        if (def.lclNum == lclNum)
        {
            return def;
        }
    }

    defs->Push({lclNum, SsaConfig::RESERVED_SSA_NUM, nullptr});
    return defs->TopRef();
}

//------------------------------------------------------------------------
// InsertParameter: Prepend a declaration without moving existing slots.
// Assigning the name is separate because a predecessor can supply its
// arguments before we reach this block in the dominator walk.
//
static BlockParameter* InsertParameter(Compiler* comp, BasicBlock* block, unsigned lclNum)
{
    assert(!comp->bbIsHandlerBeg(block));
    BlockParameter* const first = block->bbParams.Head;
    unsigned const        slot  = first == nullptr ? 0 : first->Slot + 1;
    BlockParameter* const param =
        new (comp, CMK_SSA) BlockParameter{block, first, lclNum, SsaConfig::RESERVED_SSA_NUM, slot};
    block->bbParams.Head = param;
    JITDUMP("Added parameter V%02u at " FMT_BB " slot %u\n", lclNum, block->bbNum, slot);
    return param;
}

static void NameParameter(Compiler* comp, BlockParameter* param)
{
    LclVarDsc* const var = comp->lvaGetDesc(param->LclNum);
    param->SsaNum        = var->lvPerSsaData.AllocSsaNum(comp->getAllocator(CMK_SSA), param->Block);
    var->GetPerSsaData(param->SsaNum)->SetParameter(param);
}

//------------------------------------------------------------------------
// fgRefreshSsaFlow: Recompute reachability and dominance after a CFG edit
// whose local definitions, uses and live sets have already been repaired.
//
void Compiler::fgRefreshSsaFlow()
{
    assert(m_dfsTree == nullptr);
    m_dfsTree  = fgComputeDfs();
    m_domTree  = FlowGraphDominatorTree::Build(m_dfsTree);
    fgSsaValid = true;
}

namespace
{
struct ClonedDef
{
    GenTreeLclVar* original;
    GenTreeLclVar* clone;
    unsigned       oldNum;
    bool           merge;
};

using ClonedDefs = JitHashTable<unsigned, JitSmallPrimitiveKeyFuncs<unsigned>, ClonedDef>;

enum class SplitPart
{
    Original,
    Copy,
    Join,
    Guard
};

// Check for unsupported definitions before repairing a split. For cloned
// arms, pair the single full store to each SSA local by local number.
bool CollectSplitDefs(Compiler* comp, BasicBlock* block, SplitPart part, ClonedDefs& defs)
{
    auto collect = [&](GenTree* tree, const auto& def) {
        unsigned const lclNum = def.GetLclNum();
        if (!comp->lvaInSsa(lclNum))
        {
            return GenTree::VisitResult::Continue;
        }
        if (!tree->OperIs(GT_STORE_LCL_VAR) || (tree->AsLclVar()->GetLclNum() != lclNum) || !def.IsEntire(comp))
        {
            return GenTree::VisitResult::Abort;
        }

        GenTreeLclVar* const store  = tree->AsLclVar();
        ClonedDef* const     copies = defs.LookupPointer(lclNum);
        if (part == SplitPart::Copy)
        {
            if ((copies == nullptr) || (copies->clone != nullptr))
            {
                return GenTree::VisitResult::Abort;
            }
            copies->clone = store;
        }
        else if ((part == SplitPart::Original) && store->HasSsaName() && (copies == nullptr))
        {
            LclSsaVarDsc* const desc = comp->lvaGetDesc(store)->GetPerSsaData(store->GetSsaNum());
            defs.Set(lclNum, {store, nullptr, store->GetSsaNum(), desc->HasGlobalUse() || desc->HasPhiUse()});
        }
        else if ((part != SplitPart::Join) || !store->HasSsaName())
        {
            return GenTree::VisitResult::Abort;
        }
        return GenTree::VisitResult::Continue;
    };

    for (Statement* stmt : block->Statements())
    {
        for (GenTree* tree : stmt->TreeList())
        {
            // Uses in the suffix were local to the original block.
            if ((part == SplitPart::Join) && tree->OperIs(GT_LCL_VAR, GT_LCL_FLD))
            {
                GenTreeLclVarCommon* const use    = tree->AsLclVarCommon();
                ClonedDef* const           copies = defs.LookupPointer(use->GetLclNum());
                if ((copies != nullptr) && (copies->oldNum == use->GetSsaNum()))
                {
                    copies->merge = true;
                }
            }

            if (tree->OperIsSsaDef() && (tree->VisitLogicalLocalDefs(comp, [&](const auto& def) {
                return collect(tree, def);
            }) == GenTree::VisitResult::Abort))
            {
                return false;
            }
        }
    }
    return true;
}

// Rebind uses in one block and transfer liveness backwards. The scratch
// set uses local numbers so it can also carry untracked CSE temporaries.
BitVec UpdateSplitBlock(
    Compiler* comp, BasicBlock* block, SplitPart part, ClonedDefs& defs, BitVecTraits* traits, BitVec liveOut)
{
    if (part != SplitPart::Join)
    {
        for (BasicBlock* succ : block->Succs())
        {
            VarSetOps::UnionD(comp, block->bbLiveOut, succ->bbLiveIn);
        }
    }

    BitVec liveIn = BitVecOps::MakeCopy(traits, liveOut);
    for (Statement* stmt = block->lastStmt(); stmt != nullptr; stmt = stmt->GetPrevStmt())
    {
        for (GenTree* node = stmt->GetRootNode(); node != nullptr; node = node->gtPrev)
        {
            if (!node->OperIs(GT_LCL_VAR, GT_LCL_FLD, GT_STORE_LCL_VAR) || !node->AsLclVarCommon()->HasSsaName())
            {
                continue;
            }

            GenTreeLclVarCommon* const lcl    = node->AsLclVarCommon();
            unsigned const             lclNum = lcl->GetLclNum();
            LclVarDsc* const           var    = comp->lvaGetDesc(lclNum);
            if (node->OperIs(GT_STORE_LCL_VAR))
            {
                var->GetPerSsaData(lcl->GetSsaNum())->SetBlock(block);
                BitVecOps::RemoveElemD(traits, liveIn, lclNum);
                continue;
            }

            if ((part == SplitPart::Original) || (part == SplitPart::Copy))
            {
                ClonedDef* const copies = defs.LookupPointer(lclNum);
                if ((copies != nullptr) && (lcl->GetSsaNum() == copies->oldNum))
                {
                    lcl->SetSsaNum((part == SplitPart::Copy ? copies->clone : copies->original)->GetSsaNum());
                }
            }
            var->GetPerSsaData(lcl->GetSsaNum())->AddUse(block);
            BitVecOps::AddElemD(traits, liveIn, lclNum);
        }
        if (stmt == block->firstStmt())
        {
            break;
        }
    }

    for (BlockParameter* param : block->bbParams)
    {
        BitVecOps::AddElemD(traits, liveIn, param->LclNum);
    }

    BitVecOps::Iter iter(traits, liveIn);
    unsigned        num;
    while (iter.NextElem(&num))
    {
        LclVarDsc* const var = comp->lvaGetDesc(num);
        if (var->lvTracked)
        {
            VarSetOps::AddElemD(comp, block->bbLiveIn, var->lvVarIndex);
        }
        else
        {
            comp->AddInsertedSsaLiveIn(block, num);
        }
    }
    return liveIn;
}

BitVec UpdateSplitJoin(Compiler* comp, BasicBlock* prefix, BasicBlock* join, ClonedDefs& defs, BitVecTraits* traits)
{
    // Only the join inherits the outgoing edges of the original block.
    BitVec live = BitVecOps::MakeEmpty(traits);
    if (join != nullptr)
    {
        VarSetOps::Assign(comp, join->bbLiveOut, prefix->bbLiveOut);
        VarSetOps::Iter iter(comp, join->bbLiveOut);
        unsigned        index;
        while (iter.NextElem(&index))
        {
            BitVecOps::AddElemD(traits, live, comp->lvaTrackedIndexToLclNum(index));
        }
        if (comp->m_insertedSsaLocalsLiveIn != nullptr)
        {
            for (unsigned num = 0; num < comp->lvaCount; num++)
            {
                LclVarDsc* const var = comp->lvaGetDesc(num);
                if (var->lvInSsa && !var->lvTracked)
                {
                    for (BasicBlock* succ : join->Succs())
                    {
                        if (comp->IsInsertedSsaLiveIn(succ, num))
                        {
                            BitVecOps::AddElemD(traits, live, num);
                            break;
                        }
                    }
                }
            }
        }
        live = UpdateSplitBlock(comp, join, SplitPart::Join, defs, traits, live);
    }

    return live;
}

void NameSplitDef(Compiler* comp, BasicBlock* block, GenTreeLclVar* store, ValueNumPair vn)
{
    LclVarDsc* const var              = comp->lvaGetDesc(store);
    unsigned const   num              = var->lvPerSsaData.AllocSsaNum(comp->getAllocator(CMK_SSA), block, store);
    var->GetPerSsaData(num)->m_vnPair = vn;
    store->SetSsaNum(num);
}
} // namespace

//------------------------------------------------------------------------
// RepairClonedBlock: Repair local SSA for two copies of a straight-line
// region. The prefix now leads to a chain of guards, followed in layout
// order by the slow and fast arms. Both arms return or meet at a new join
// containing the original suffix. No exceptional edges are supported.
//
// Give each escaping definition's old name to the join so downstream uses
// and arguments on the original outgoing edges need no substitution.
//
bool SsaBuilder::RepairClonedBlock(
    Compiler* comp, BasicBlock* prefix, BasicBlock* fast, BasicBlock* slow, BasicBlock* join)
{
    if (prefix->hasTryIndex() || prefix->hasHndIndex() || ((join != nullptr) && join->KindIs(BBJ_CALLFINALLY)))
    {
        return false;
    }

    ClonedDefs defs(comp->getAllocator(CMK_SSA));
    if (!CollectSplitDefs(comp, fast, SplitPart::Original, defs) ||
        !CollectSplitDefs(comp, slow, SplitPart::Copy, defs) ||
        ((join != nullptr) && !CollectSplitDefs(comp, join, SplitPart::Join, defs)))
    {
        return false;
    }
    for (BasicBlock* guard = prefix->Next(); guard != slow; guard = guard->Next())
    {
        if (!CollectSplitDefs(comp, guard, SplitPart::Guard, defs))
        {
            return false;
        }
    }

    for (ClonedDefs::Node* entry : ClonedDefs::KeyValueIteration(&defs))
    {
        if (entry->GetValueRef().clone == nullptr)
        {
            return false;
        }
    }

    for (ClonedDefs::Node* entry : ClonedDefs::KeyValueIteration(&defs))
    {
        ClonedDef&   copies = entry->GetValueRef();
        unsigned     lclNum = entry->GetKey();
        LclVarDsc*   var    = comp->lvaGetDesc(lclNum);
        ValueNumPair vn     = var->GetPerSsaData(copies.oldNum)->m_vnPair;
        NameSplitDef(comp, slow, copies.clone, vn);
        if ((join != nullptr) && copies.merge)
        {
            NameSplitDef(comp, fast, copies.original, vn);
            BlockParameter* const phi  = InsertParameter(comp, join, lclNum);
            phi->SsaNum                = copies.oldNum;
            LclSsaVarDsc* const result = var->GetPerSsaData(copies.oldNum);
            result->SetBlock(join);
            result->SetParameter(phi);
            for (BasicBlock* arm : {fast, slow})
            {
                FlowEdge* edge = arm->GetTargetEdge();
                edge->InitArgument(comp, phi, (arm == fast ? copies.original : copies.clone)->GetSsaNum());
                edge->SetArgumentVN(phi, vn);
            }
            JITDUMP("Reused V%02u.%u at cloned join " FMT_BB "\n", lclNum, copies.oldNum, join->bbNum);
        }
        else
        {
            var->GetPerSsaData(copies.oldNum)->SetBlock(fast);
        }
    }

    BitVecTraits traits(comp->lvaCount, comp);
    BitVec       live = UpdateSplitJoin(comp, prefix, join, defs, &traits);

    BitVec slowIn = UpdateSplitBlock(comp, slow, SplitPart::Copy, defs, &traits, live);
    live          = UpdateSplitBlock(comp, fast, SplitPart::Original, defs, &traits, live);
    for (BasicBlock* guard = slow->Prev(); guard != prefix; guard = guard->Prev())
    {
        // A failed guard goes to the slow arm. A folded guard may only
        // have one successor, so the union can be conservative.
        BitVecOps::UnionD(&traits, live, slowIn);
        live = UpdateSplitBlock(comp, guard, SplitPart::Guard, defs, &traits, live);
    }
    VarSetOps::Assign(comp, prefix->bbLiveOut, prefix->Next()->bbLiveIn);
    return true;
}

//------------------------------------------------------------------------
// RepairConditionalResult: A split expression now reads a fresh temporary
// at the join. The guard assigns its default value and the fast path
// overwrites it. Both right-hand sides must already have VNs.
//
bool SsaBuilder::RepairConditionalResult(Compiler*             comp,
                                         BasicBlock*           prefix,
                                         const UseDefLocation& initial,
                                         const UseDefLocation& update,
                                         const UseDefLocation& result)
{
    BasicBlock* const guard = initial.Block;
    BasicBlock* const fast  = update.Block;
    BasicBlock* const join  = result.Block;
    assert(guard->KindIs(BBJ_COND) && (guard->GetTrueTarget() == join) && (guard->GetFalseTarget() == fast));
    assert(fast->KindIs(BBJ_ALWAYS) && (fast->GetTarget() == join));

    ClonedDefs defs(comp->getAllocator(CMK_SSA));
    if (prefix->hasTryIndex() || prefix->hasHndIndex() || join->KindIs(BBJ_CALLFINALLY) ||
        !CollectSplitDefs(comp, join, SplitPart::Join, defs) ||
        !CollectSplitDefs(comp, guard, SplitPart::Guard, defs) || !CollectSplitDefs(comp, fast, SplitPart::Guard, defs))
    {
        return false;
    }

    unsigned const   lclNum = result.Tree->GetLclNum();
    LclVarDsc* const var    = comp->lvaGetDesc(lclNum);
    assert(!var->lvInSsa && !var->lvTracked);
    var->lvInSsa = true;

    BlockParameter* const phi = InsertParameter(comp, join, lclNum);
    ArrayStack<FlowEdge*> inputs(comp->getAllocator(CMK_ValueNumber));
    for (FlowEdge* const edge : join->PredEdges())
    {
        BasicBlock* const pred = edge->getSourceBlock();
        assert((pred == guard) || (pred == fast));
        GenTreeLclVar* const store = (pred == guard) ? initial.Tree : update.Tree;
        assert((store->GetLclNum() == lclNum) && store->Data()->gtVNPair.BothDefined());
        NameSplitDef(comp, pred, store, comp->vnStore->VNPNormalPair(store->Data()->gtVNPair));
        store->gtVNPair = comp->vnStore->VNPForVoid();
        edge->InitArgument(comp, phi, store->GetSsaNum());
        inputs.Push(edge);
    }
    assert(inputs.Height() == 2);

    // Unlike cloned definitions, the two inputs need not have the same VN.
    NameParameter(comp, phi);
    comp->fgValueNumberPhiDef(phi, inputs);
    result.Tree->SetSsaNum(phi->SsaNum);
    result.Tree->gtVNPair = var->GetPerSsaData(phi->SsaNum)->m_vnPair;

    BitVecTraits traits(comp->lvaCount, comp);
    BitVec       live   = UpdateSplitJoin(comp, prefix, join, defs, &traits);
    BitVec       fastIn = UpdateSplitBlock(comp, fast, SplitPart::Guard, defs, &traits, live);
    BitVecOps::UnionD(&traits, live, fastIn);
    UpdateSplitBlock(comp, guard, SplitPart::Guard, defs, &traits, live);
    VarSetOps::Assign(comp, prefix->bbLiveOut, guard->bbLiveIn);
    return true;
}

//------------------------------------------------------------------------
// AddBlockArguments: Supply the SSA names reaching the end of the source
// block to the destination's parameters. Duplicate switch cases share an
// edge and therefore a single argument vector.
//
void SsaBuilder::AddBlockArguments(FlowEdge* edge)
{
    BasicBlock* const block = edge->getDestinationBlock();
    if (block->bbParams.Head == nullptr)
    {
        return;
    }

    assert(!m_compiler->bbIsHandlerBeg(block));
    if (edge->ArgumentCount() != 0)
    {
        assert(edge->getDupCount() > 1);
        return;
    }

    for (BlockParameter* const phi : block->bbParams)
    {
        edge->InitArgument(m_compiler, phi, m_renameStack.Top(phi->LclNum));
    }
    JITDUMP("Block arguments " FMT_BB " -> " FMT_BB " (count %u)\n", edge->getSourceBlock()->bbNum, block->bbNum,
            edge->ArgumentCount());
}

// Declare parameters for locals live at their iterated dominance frontiers.
// Handler entries have separate definitions for exceptional inputs.
void SsaBuilder::InsertBlockParameters()
{
    JITDUMP("*************** In SsaBuilder::InsertBlockParameters()\n");

    FlowGraphDfsTree* dfsTree   = m_compiler->m_dfsTree;
    BasicBlock**      postOrder = dfsTree->GetPostOrder();
    unsigned          count     = dfsTree->GetPostOrderCount();

    // Compute dominance frontier.
    m_compiler->m_domFrontiers = FlowGraphDominanceFrontiers::Build(m_compiler->m_domTree);
    EndPhase(PHASE_BUILD_SSA_DF);

    DBEXEC(m_compiler->verboseSsa, m_compiler->m_domTree->Dump());

    // Use the same IDF vector for all blocks to avoid unnecessary memory allocations
    BlkVector blockIDF(m_allocator);

    JITDUMP("Declaring block parameters:\n");

    for (unsigned i = 0; i < count; ++i)
    {
        BasicBlock* block = postOrder[i];
        DBG_SSA_JITDUMP("Considering dominance frontier of block " FMT_BB ":\n", block->bbNum);

        // Only blocks with definitions can require phis.
        //
        if ((block->bbMemoryDef == emptyMemoryKindSet) && VarSetOps::IsEmpty(m_compiler, block->bbVarDef))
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

            // For each block "bbInDomFront" that is in the dominance frontier of "block"...
            for (BasicBlock* bbInDomFront : blockIDF)
            {
                DBG_SSA_JITDUMP("     Considering " FMT_BB " in dom frontier of " FMT_BB ":\n", bbInDomFront->bbNum,
                                block->bbNum);

                // Check if variable "lclNum" is live in block "*iterBlk".
                if (!VarSetOps::IsMember(m_compiler, bbInDomFront->bbLiveIn, varIndex))
                {
                    continue;
                }

                if (m_compiler->bbIsHandlerBeg(bbInDomFront))
                {
                    EnsureHandlerEntryDef(m_compiler, bbInDomFront, lclNum);
                    continue;
                }

                if (bbInDomFront->bbParams.Find(lclNum) == nullptr)
                {
                    InsertParameter(m_compiler, bbInDomFront, lclNum);
                }
            }
        }

        // Now make a similar phi definition if the block defines memory.
        if (block->bbMemoryDef != emptyMemoryKindSet)
        {
            // For each block "bbInDomFront" that is in the dominance frontier of "block".
            for (BasicBlock* bbInDomFront : blockIDF)
            {
                DBG_SSA_JITDUMP("     Considering " FMT_BB " in dom frontier of " FMT_BB " for Memory phis:\n",
                                bbInDomFront->bbNum, block->bbNum);

                MemoryKindSet defs = block->bbMemoryDef & bbInDomFront->bbMemoryLiveIn;
                if (m_compiler->byrefStatesMatchGcHeapStates)
                {
                    // In shared mode ByrefExposed determines both incoming names.
                    defs = ((defs & memoryKindSet(ByrefExposed)) != 0) ? fullMemoryKindSet : emptyMemoryKindSet;
                }
                bbInDomFront->bbMemoryEntryDef |= defs;
            }
        }
    }
    EndPhase(PHASE_BUILD_SSA_INSERT_PHIS);
}

//------------------------------------------------------------------------
// RenameDef: Rename the logical local definitions of a store or call.
//
// Arguments:
//    defNode - The store/GT_CALL node that generates the definition
//    block   - The basic block that contains `defNode`
//
void SsaBuilder::RenameDef(GenTree* defNode, BasicBlock* block)
{
    assert(defNode->OperIsStore() || defNode->OperIs(GT_CALL));

    defNode->VisitLogicalLocalDefs(m_compiler, [&](const auto& def) {
        GenTree* localDefNode = def.GetDefNode();
        assert((localDefNode->gtFlags & GTF_VAR_DEF) != 0);
        assert(def.IsEntire(m_compiler) || ((localDefNode->gtFlags & GTF_VAR_USEASG) != 0));

        unsigned lclNum = def.GetLclNum();
        if (m_compiler->lvaInSsa(lclNum))
        {
            def.SetSsaNum(m_compiler, RenamePushDef(defNode, block, lclNum, def.IsEntire(m_compiler)));
            assert(!m_compiler->lvaGetDesc(lclNum)->IsAddressExposed());
        }

        return GenTree::VisitResult::Continue;
    });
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
            assert(block->HasMemoryEntryDef(memoryKind) == block->HasMemoryEntryDef(ByrefExposed));
            // so we will have already allocated a defnum for it if needed.
            assert(memoryKind > ByrefExposed);

            block->bbMemorySsaNumIn[memoryKind] = m_renameStack.TopMemory(ByrefExposed);
        }
        else
        {
            // Does this block define a new incoming memory name?
            if (block->HasMemoryEntryDef(memoryKind))
            {
                unsigned ssaNum = NewMemoryName(m_compiler);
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

    // Materialize opaque definitions recorded for this handler entry. These stand in for
    // handler phis, so like phi defs they do not push into enclosing handler phis themselves.
    if ((m_compiler->m_handlerEntryDefs != nullptr) && block->hasHndIndex())
    {
        ArrayStack<Compiler::HandlerEntryDef>* defs;
        if (m_compiler->m_handlerEntryDefs->Lookup(block, &defs))
        {
            assert(m_compiler->bbIsHandlerBeg(block));
            for (int i = 0; i < defs->Height(); i++)
            {
                Compiler::HandlerEntryDef& def = defs->BottomRef(i);
                assert(def.ssaNum == SsaConfig::RESERVED_SSA_NUM);
                def.ssaNum = m_compiler->lvaGetDesc(def.lclNum)->lvPerSsaData.AllocSsaNum(m_allocator, block);
                m_renameStack.Push(block, def.lclNum, def.ssaNum);
                DBG_SSA_JITDUMP("Handler entry def for V%02u at " FMT_BB " is %d.\n", def.lclNum, block->bbNum,
                                def.ssaNum);
            }
        }
    }

    for (BlockParameter* param : block->bbParams)
    {
        NameParameter(m_compiler, param);
        m_renameStack.Push(block, param->LclNum, param->SsaNum);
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

        // Record the outgoing memory state. Intermediate stores update VN's current
        // memory state directly; handlers have opaque entry states and need no snapshots.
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
                unsigned ssaNum = NewMemoryName(m_compiler);
                m_renameStack.PushMemory(memoryKind, block, ssaNum);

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
// AddArgumentsToSuccessors: Supply local arguments on regular edges to successors.
//
// Arguments:
//    block - The block
//
void SsaBuilder::AddArgumentsToSuccessors(BasicBlock* block)
{
    for (FlowEdge* const edge : block->SuccEdges())
    {
        BasicBlock* const succ = edge->getDestinationBlock();
        if (m_compiler->bbIsHandlerBeg(succ))
        {
            // Preserve normal finally inputs only for the dedicated entry-value
            // proof. Generic SSA consumers must see an opaque definition, not a
            // phi that omits its exceptional inputs.
            if (block->KindIs(BBJ_CALLFINALLY) && block->TargetIs(succ) && (m_compiler->m_handlerEntryDefs != nullptr))
            {
                assert(m_compiler->bbIsFinallyEntry(succ));
                ArrayStack<Compiler::HandlerEntryDef>* defs;
                if (m_compiler->m_handlerEntryDefs->Lookup(succ, &defs))
                {
                    for (int i = 0; i < defs->Height(); i++)
                    {
                        Compiler::HandlerEntryDef& def = defs->BottomRef(i);
                        if (def.normalInputs == nullptr)
                        {
                            def.normalInputs = new (m_allocator) ArrayStack<Compiler::HandlerEntryInput>(m_allocator);
                        }

                        unsigned ssaNum = m_renameStack.Top(def.lclNum);
                        def.normalInputs->Push({block, ssaNum});
                        m_compiler->lvaGetDesc(def.lclNum)->GetPerSsaData(ssaNum)->AddPhiUse(succ);
                    }
                }
            }

            // Handler memory has an opaque entry state as well.
            continue;
        }

        AddBlockArguments(edge);
    }
}

#ifdef DEBUG
//------------------------------------------------------------------------
// CheckBlockArguments: Check the complete edge/parameter correspondence while
// the dominator tree and all predecessor edges still match SSA construction.
//
void SsaBuilder::CheckBlockArguments()
{
    for (BasicBlock* const block : m_compiler->Blocks())
    {
        for (FlowEdge* const edge : block->PredEdges())
        {
            BasicBlock* const pred = edge->getSourceBlock();
            if (!m_compiler->m_dfsTree->Contains(pred))
            {
                continue;
            }

            unsigned remaining = edge->ArgumentCount();
            for (BlockParameter* const phi : block->bbParams)
            {
                assert(phi->Block == block);
                assert((remaining > 0) && (phi->Slot == remaining - 1));
                remaining--;
                const SsaArgument* const arg = edge->Argument(phi);
                assert(arg != nullptr);
                BasicBlock* const def = m_compiler->lvaGetDesc(phi->LclNum)->GetPerSsaData(arg->ssaNum)->GetBlock();
                assert((def == nullptr) || m_compiler->m_domTree->Dominates(def, pred));
            }
            assert(remaining == 0);
        }
    }
}
#endif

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
    for (unsigned lclNum = 0; lclNum < m_compiler->lvaCount; lclNum++)
    {
        if (!m_compiler->lvaInSsa(lclNum))
        {
            continue;
        }

        m_compiler->Metrics.VarsInSsa++;

        LclVarDsc* varDsc = m_compiler->lvaGetDesc(lclNum);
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
    unsigned initMemorySsaNum = NewMemoryName(m_compiler);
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
            m_builder->AddArgumentsToSuccessors(block);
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
// Declare parameters using liveness and dominance frontiers. During the
// dominator walk, assign names to parameters before processing statements
// and bind arguments on outgoing edges after the last statement.
//
// @see "A simple, fast dominance algorithm" by Keith D. Cooper, Timothy J. Harvey, Ken Kennedy.
// @see Briggs, Cooper, Harvey and Simpson "Practical Improvements to the Construction
//      and Destruction of Static Single Assignment Form."
//
void SsaBuilder::Build()
{
    JITDUMP("*************** In SsaBuilder::Build()\n");

    // Discard any handler entry defs from an earlier OptRepeat iteration.
    m_compiler->m_handlerEntryDefs = nullptr;
    m_compiler->m_ehNestDefVars    = nullptr;

    // Compute liveness on the graph.
    m_compiler->fgSsaLiveness();
    EndPhase(PHASE_BUILD_SSA_LIVENESS);

    // Collect per-EH-nest defined variables for the finally merge acceptance check.
    if (m_compiler->compHndBBtabCount > 0)
    {
        unsigned const count = m_compiler->compHndBBtabCount;
        VARSET_TP*     sets  = m_compiler->getAllocator(CMK_SSA).allocate<VARSET_TP>(count);
        for (unsigned i = 0; i < count; i++)
        {
            sets[i] = VarSetOps::MakeEmpty(m_compiler);
        }

        for (BasicBlock* const block : m_compiler->Blocks())
        {
            unsigned clause;
            if (block->hasHndIndex())
            {
                clause = block->getHndIndex();
            }
            else if (block->hasTryIndex())
            {
                clause = block->getTryIndex();
            }
            else
            {
                continue;
            }

            VarSetOps::UnionD(m_compiler, sets[m_compiler->ehOutermostRegionIndex(clause)], block->bbVarDef);
        }

        m_compiler->m_ehNestDefVars = sets;
    }

    m_compiler->optRemoveRedundantZeroInits();
    EndPhase(PHASE_ZERO_INITS);

    // Mark all variables that will be tracked by SSA
    for (unsigned lclNum = 0; lclNum < m_compiler->lvaCount; lclNum++)
    {
        m_compiler->lvaTable[lclNum].lvInSsa = m_compiler->lvaGetDesc(lclNum)->lvTracked;
    }

    // Declare block parameters.
    InsertBlockParameters();

    // Rename local variables and collect UD information for each ssa var.
    RenameVariables();
    INDEBUG(CheckBlockArguments();)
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
//   useBlock    - Block containing the use
//   ssaNum      - Reaching SSA name
//
void IncrementalLiveInBuilder::MarkLiveInBackwards(unsigned lclNum, BasicBlock* useBlock, unsigned ssaNum)
{
    BasicBlock* const defBlock = m_compiler->lvaGetDesc(lclNum)->GetPerSsaData(ssaNum)->GetBlock();
    if (useBlock == defBlock)
    {
        // No work to be done
        return;
    }

    if (!m_compiler->AddInsertedSsaLiveIn(useBlock, lclNum))
    {
        // We've already marked this block as live-in before -- no need to
        // repeat that work (everyone should agree on reaching defs)
        return;
    }

    m_queue.Reset();
    m_queue.Push(useBlock);

    while (!m_queue.Empty())
    {
        BasicBlock* block = m_queue.Pop();

        for (FlowEdge* edge = m_compiler->BlockPredsWithEH(block); edge != nullptr; edge = edge->getNextPredEdge())
        {
            BasicBlock* pred = edge->getSourceBlock();
            if (pred == defBlock)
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
// InsertLocalParameter: Make the value of source available at target
// when a new path bypasses source. Before the redirect, source is the
// reaching definition on every input of a live block without a parameter.
// Keep the original VN as a conservative description of the value. The
// remaining inputs at source no longer describe all uses of that VN.
//
void IncrementalSsaBuilder::InsertLocalParameter(Compiler* comp, BlockParameter* source, BasicBlock* target)
{
    const unsigned lclNum = source->LclNum;
    if (comp->bbIsHandlerBeg(target) || !comp->optLocalIsLiveIntoBlock(lclNum, target))
    {
        return;
    }

    source->HasSplitUses = true;
    if (target->bbParams.Find(lclNum) != nullptr)
    {
        return;
    }

    const unsigned     oldNum = source->SsaNum;
    LclVarDsc* const   var    = comp->lvaGetDesc(lclNum);
    const ValueNumPair vn     = var->GetPerSsaData(oldNum)->m_vnPair;

    auto addParameter = [&](BasicBlock* block) {
        BlockParameter* const param = InsertParameter(comp, block, lclNum);
        NameParameter(comp, param);
        var->GetPerSsaData(param->SsaNum)->m_vnPair = vn;
        for (FlowEdge* pred : block->PredEdges())
        {
            pred->InitArgument(comp, param, oldNum);
            pred->SetArgumentVN(param, vn);
        }
        JITDUMP("Split V%02u.%u at " FMT_BB " into V%02u.%u\n", lclNum, oldNum, block->bbNum, lclNum, param->SsaNum);
        return param;
    };

    // Propagate the new reaching name along single-predecessor paths.
    // A parameter at each live join stops the walk, including on cycles.
    struct Rename
    {
        BasicBlock* block;
        unsigned    num;
    };
    ArrayStack<Rename> work(comp->getAllocator(CMK_SSA));
    work.Push({target, addParameter(target)->SsaNum});
    while (!work.Empty())
    {
        const Rename        item   = work.Pop();
        BasicBlock* const   block  = item.block;
        LclSsaVarDsc* const def    = var->GetPerSsaData(item.num);
        bool                killed = false;
        for (Statement* stmt : block->Statements())
        {
            for (GenTree* tree : stmt->TreeList())
            {
                if (tree->OperIsSsaDef())
                {
                    tree->VisitLogicalLocalDefs(comp, [&](const auto& dest) {
                        if (dest.GetLclNum() != lclNum)
                        {
                            return GenTree::VisitResult::Continue;
                        }
                        LclSsaVarDsc* const store = var->GetPerSsaData(dest.GetSsaNum(comp));
                        if (store->GetUseDefSsaNum() == oldNum)
                        {
                            store->SetUseDefSsaNum(item.num);
                            def->AddUse(block);
                        }
                        killed = true;
                        return GenTree::VisitResult::Abort;
                    });
                    if (killed)
                    {
                        break;
                    }
                }
                else if (tree->OperIsLocalRead())
                {
                    GenTreeLclVarCommon* const use = tree->AsLclVarCommon();
                    if ((use->GetLclNum() == lclNum) && (use->GetSsaNum() == oldNum))
                    {
                        use->SetSsaNum(item.num);
                        def->AddUse(block);
                    }
                }
            }
            if (killed)
            {
                break;
            }
        }
        if (killed)
        {
            continue;
        }

        // A handler can inherit the old name without an explicit entry
        // definition. In that case the split also reaches the handler and
        // any continuation of a finally. Never model exceptions as regular
        // incoming arguments.
        auto visitHandler = [&](BasicBlock* handler) {
            if (comp->optLocalIsLiveIntoBlock(lclNum, handler))
            {
                Compiler::HandlerEntryDef& entry = EnsureHandlerEntryDef(comp, handler, lclNum);
                if (entry.ssaNum == SsaConfig::RESERVED_SSA_NUM)
                {
                    entry.ssaNum = var->lvPerSsaData.AllocSsaNum(comp->getAllocator(CMK_SSA), handler);
                    var->GetPerSsaData(entry.ssaNum)->m_vnPair = vn;
                    work.Push({handler, entry.ssaNum});
                }
                else if (block->KindIs(BBJ_CALLFINALLY) && (entry.normalInputs != nullptr))
                {
                    for (Compiler::HandlerEntryInput& input : entry.normalInputs->BottomUpOrder())
                    {
                        if ((input.block == block) && (input.ssaNum == oldNum))
                        {
                            input.ssaNum = item.num;
                            var->GetPerSsaData(item.num)->AddPhiUse(handler);
                        }
                    }
                }
            }
            return BasicBlockVisit::Continue;
        };

        if (block->HasPotentialEHSuccs(comp))
        {
            block->VisitEHSuccs(comp, visitHandler);
        }

        for (FlowEdge* edge : block->SuccEdges())
        {
            BasicBlock* const succ = edge->getDestinationBlock();
            if (comp->bbIsHandlerBeg(succ))
            {
                visitHandler(succ);
                continue;
            }

            if (!comp->optLocalIsLiveIntoBlock(lclNum, succ))
            {
                continue;
            }

            BlockParameter* merge = succ->bbParams.Find(lclNum);
            if (merge == nullptr)
            {
                if (succ->GetUniquePred(comp) == block)
                {
                    work.Push({succ, item.num});
                    continue;
                }
                merge = addParameter(succ);
                work.Push({succ, merge->SsaNum});
            }

            const SsaArgument* const arg = edge->Argument(merge);
            if ((arg != nullptr) && (arg->ssaNum == oldNum))
            {
                edge->ReplaceArgument(comp, merge, item.num);
            }
        }
    }
}

//------------------------------------------------------------------------
// CheckMemoryInputs: A live memory state without an entry definition
// must have the same reaching name along every regular incoming edge.
// Only a block that writes memory can change its name before exit.
//
#ifdef DEBUG
void IncrementalSsaBuilder::CheckMemoryInputs(Compiler* comp)
{
    for (BasicBlock* const block : comp->Blocks())
    {
        for (MemoryKind kind : allMemoryKinds())
        {
            const bool definesMemory = (block->bbMemoryDef & memoryKindSet(kind)) != 0;
            assert(definesMemory == (block->bbMemorySsaNumIn[kind] != block->bbMemorySsaNumOut[kind]));

            MemoryKindSet const live = comp->byrefStatesMatchGcHeapStates ? fullMemoryKindSet : memoryKindSet(kind);
            if (!block->HasMemoryEntryDef(kind) && ((block->bbMemoryLiveIn & live) != 0))
            {
                for (BasicBlock* const pred : block->PredBlocks())
                {
                    assert(block->bbMemorySsaNumIn[kind] == pred->bbMemorySsaNumOut[kind]);
                }
            }
        }
    }
}
#endif

//------------------------------------------------------------------------
// InsertMemoryParameter: Prepare a live memory input for a new shortcut
// carrying a different name. The shortcut replaces an existing path with
// no intervening write. Its state was already included in the old VN, so
// that VN remains conservative for the merge and all its existing users.
//
// Incoming names are implicit on predecessor edges. Propagate the new
// reaching name until a write, an existing parameter or the end of its
// live range. Visit siblings first so a diamond that passes the same name
// through both arms generally needs no second parameter. Once assigned,
// a name stays valid even if more predecessors change, since any join
// with an unvisited input still carrying oldName gets its own parameter.
//
void IncrementalSsaBuilder::InsertMemoryParameter(Compiler* comp, BasicBlock* target, MemoryKind kind)
{
    assert(!target->HasMemoryEntryDef(kind));
    const MemoryKindSet     kinds   = comp->byrefStatesMatchGcHeapStates ? fullMemoryKindSet : memoryKindSet(kind);
    const unsigned          oldName = target->bbMemorySsaNumIn[kind];
    const ValueNumPair      vn      = comp->GetMemoryPerSsaData(oldName)->m_vnPair;
    ArrayStack<BasicBlock*> work(comp->getAllocator(CMK_SSA));
    work.Push(target);
    for (int i = 0; i < work.Height(); i++)
    {
        BasicBlock* const block = work.Bottom(i);
        if (block->HasMemoryEntryDef(kind) || ((block->bbMemoryLiveIn & kinds) == 0) ||
            (block->bbMemorySsaNumIn[kind] != oldName))
        {
            continue;
        }

        unsigned name = SsaConfig::RESERVED_SSA_NUM;
        if (block != target)
        {
            for (BasicBlock* const pred : block->PredBlocks())
            {
                const unsigned incoming = pred->bbMemorySsaNumOut[kind];
                if ((name != SsaConfig::RESERVED_SSA_NUM) && (name != incoming))
                {
                    name = SsaConfig::RESERVED_SSA_NUM;
                    break;
                }
                name = incoming;
            }
        }

        if (name == SsaConfig::RESERVED_SSA_NUM)
        {
            name                                      = SsaBuilder::NewMemoryName(comp);
            comp->GetMemoryPerSsaData(name)->m_vnPair = vn;
            block->bbMemoryEntryDef |= kinds;
            JITDUMP("Added %s memory parameter m:%u at " FMT_BB " (was m:%u)\n", memoryKindNames[kind], name,
                    block->bbNum, oldName);
        }

        assert(name != oldName);
        const bool passesThrough = block->bbMemorySsaNumOut[kind] == oldName;
        for (MemoryKind k : allMemoryKinds())
        {
            if ((kinds & memoryKindSet(k)) != 0)
            {
                assert(block->bbMemorySsaNumIn[k] == oldName);
                block->bbMemorySsaNumIn[k] = name;
                if (passesThrough)
                {
                    assert(block->bbMemorySsaNumOut[k] == oldName);
                    block->bbMemorySsaNumOut[k] = name;
                }
            }
        }

        if (passesThrough)
        {
            for (BasicBlock* succ : block->Succs())
            {
                work.Push(succ);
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
//   SSA number of the reaching store or block parameter.
//
unsigned IncrementalSsaBuilder::FindOrCreateReachingDef(const UseDefLocation& use)
{
    for (BasicBlock* dom = use.Block; dom != nullptr; dom = dom->bbIDom)
    {
        UseDefLocation reachingDef;
        if (BitVecOps::IsMember(&m_poTraits, m_defBlocks, dom->bbPostorderNum) &&
            FindReachingDefInBlock(use, dom, &reachingDef))
        {
            return reachingDef.Tree->GetSsaNum();
        }

        if (BitVecOps::IsMember(&m_poTraits, m_iteratedDominanceFrontiers, dom->bbPostorderNum))
        {
            BlockParameter* phi = dom->bbParams.Find(m_lclNum);
            if (phi == nullptr)
            {
                phi = InsertParameter(m_compiler, dom, m_lclNum);
                NameParameter(m_compiler, phi);

                // A parameter is live at block entry.
                bool marked = m_compiler->AddInsertedSsaLiveIn(dom, m_lclNum);
                assert(marked);

                // Collect inputs in predecessor order as we bind them. Incremental
                // VN needs neither a second walk nor the full VN pass's ordering.
                ArrayStack<FlowEdge*> inputs(m_compiler->getAllocator(CMK_ValueNumber));
                for (FlowEdge* const predEdge : dom->PredEdges())
                {
                    BasicBlock* pred = predEdge->getSourceBlock();
                    if (!m_compiler->m_dfsTree->Contains(pred))
                    {
                        continue;
                    }

                    unsigned const input = FindOrCreateReachingDef(UseDefLocation(pred, nullptr, nullptr));
                    predEdge->InitArgument(m_compiler, phi, input);
                    inputs.Push(predEdge);
                    m_liveInBuilder.MarkLiveInBackwards(m_lclNum, pred, input);
                }

                m_compiler->fgValueNumberPhiDef(phi, inputs);
            }
            return phi->SsaNum;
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

    *def = UseDefLocation(block, latestDefStmt, latestTree);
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
    // candidate blocks. Declare parameters lazily to get pruned SSA.
    BlkVector idf(m_compiler->getAllocator(CMK_SSA));

    for (UseDefLocation& def : m_defs.BottomUpOrder())
    {
        BasicBlock* block = def.Block;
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
        if (m_compiler->m_dfsTree->Contains(def.Block))
        {
            BitVecOps::AddElemD(&m_poTraits, m_defBlocks, def.Block->bbPostorderNum);
        }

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

    unsigned ssaNum;
    if ((m_defs.Height() == 1) || !m_compiler->m_dfsTree->Contains(use.Block))
    {
        ssaNum = m_defs.BottomRef(0).Tree->GetSsaNum();
    }
    else
    {
        ssaNum = FindOrCreateReachingDef(use);
    }

    JITDUMP("  Reaching definition V%02u.%u\n", m_lclNum, ssaNum);
    use.Tree->SetSsaNum(ssaNum);
    m_liveInBuilder.MarkLiveInBackwards(m_lclNum, use.Block, ssaNum);
    m_compiler->lvaGetDesc(m_lclNum)->GetPerSsaData(ssaNum)->AddUse(use.Block);
}
