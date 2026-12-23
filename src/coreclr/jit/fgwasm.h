// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#ifndef FGWASM_H
#define FGWASM_H

// Forward declarations
//
class Scc;

//------------------------------------------------------------------------------
// WasmSuccessorEnumerator: adapter for visiting Wasm successors in a DFS
//
class WasmSuccessorEnumerator
{
    BasicBlock* m_block;
    union
    {
        // We store up to 4 successors inline in the enumerator. For ASP.NET
        // and libraries.pmi this is enough in 99.7% of cases.
        BasicBlock*  m_successors[4];
        BasicBlock** m_pSuccessors;
    };

    unsigned m_numSuccs;
    unsigned m_curSucc = UINT_MAX;

public:
    // Constructs an enumerator of all `block`'s successors.
    WasmSuccessorEnumerator(Compiler* comp, BasicBlock* block, const bool useProfile = false);

    // Gets the block whose successors are enumerated.
    BasicBlock* Block()
    {
        return m_block;
    }

    // Returns the next available successor or `nullptr` if there are no more successors.
    BasicBlock* NextSuccessor()
    {
        m_curSucc++;
        if (m_curSucc >= m_numSuccs)
        {
            return nullptr;
        }

        if (m_numSuccs <= ArrLen(m_successors))
        {
            return m_successors[m_curSucc];
        }

        return m_pSuccessors[m_curSucc];
    }

    // iterator support
    // for (BasicBlock* const succ : WasmSuccessorEnumerator(...))

    class Iterator
    {
    private:
        WasmSuccessorEnumerator* m_enumerator;
        BasicBlock*              m_block;

        void advance()
        {
            if (m_enumerator != nullptr)
            {
                m_block = m_enumerator->NextSuccessor();
            }
        }

    public:

        Iterator(WasmSuccessorEnumerator* enumerator)
            : m_enumerator(enumerator)
            , m_block(nullptr)
        {
            advance();
        }

        BasicBlock* operator*() const
        {
            assert(m_block != nullptr);
            return m_block;
        }

        Iterator& operator++()
        {
            advance();
            return *this;
        }

        bool operator!=(const Iterator& other) const
        {
            return m_block != other.m_block;
        }
    };

    Iterator begin()
    {
        return Iterator(this);
    }

    Iterator end()
    {
        return Iterator(nullptr);
    }
};

//------------------------------------------------------------------------
// WasmInterval
//
// Represents a Wasm BLOCK/END or LOOP/END span in the linearized
// basic block list.
//
class WasmInterval
{
public:

    // interval kind
    enum class Kind
    {
        Block,
        Loop,
        Try
    };

    // Structured form a Block-kind interval is emitted as.
    //
    // If:       `if ... end`, opened by the conditional branch in the start block.
    // IfElse:   `if ... else ... end`, opened by the conditional branch in the
    //           chain start block; `else` is emitted at ElseIndex().
    // IfInner:  the Block interval subsumed by an IfElse; not emitted.
    //
    enum class IfForm
    {
        None,
        If,
        IfElse,
        IfInner
    };

private:

    // m_chain refers to the conflict set member with the lowest m_start.
    // (for "trivial" singleton conflict sets m_chain will be `this`)
    WasmInterval* m_chain;

    // True index of start
    unsigned m_start;

    // True index of end; interval ends just before this block
    unsigned m_end;

    // Largest end index of any chained interval
    unsigned m_chainEnd;

    // kind of interval
    Kind m_kind;

    // True if this is an ExnRef-result wrapper paired with a TRY (Block-kind).
    bool m_isExnRefWrapper;

    // If/else form, if any
    IfForm m_ifForm;

    // For IfElse, index of the first block of the else part
    unsigned m_elseIndex;

public:

    WasmInterval(unsigned start, unsigned end, Kind kind)
        : m_chain(nullptr)
        , m_start(start)
        , m_end(end)
        , m_chainEnd(end)
        , m_kind(kind)
        , m_isExnRefWrapper(false)
        , m_ifForm(IfForm::None)
        , m_elseIndex(0)
    {
        m_chain = this;
    }

    unsigned Start() const
    {
        return m_start;
    }

    unsigned End() const
    {
        return m_end;
    }

    unsigned ChainEnd() const
    {
        return m_chainEnd;
    }

    // Call while resolving intervals when building chains.
    WasmInterval* FetchAndUpdateChain()
    {
        if (m_chain == this)
        {
            return this;
        }

        WasmInterval* chain = m_chain->FetchAndUpdateChain();
        m_chain             = chain;
        return chain;
    }

    // Call after intervals are resolved and chains are fixed.
    WasmInterval* Chain() const
    {
        assert((m_chain == this) || (m_chain == m_chain->Chain()));
        return m_chain;
    }

    bool IsBlock() const
    {
        return m_kind == Kind::Block;
    }

    bool IsLoop() const
    {
        return m_kind == Kind::Loop;
    }

    bool IsTry() const
    {
        return m_kind == Kind::Try;
    }

    // True if this Block-kind interval is the [exnref]-result wrapper paired with a TRY.
    //
    bool IsExnRefWrapper() const
    {
        return m_isExnRefWrapper;
    }

    // True if this interval is emitted as an `if` opened by a conditional branch.
    //
    bool IsIf() const
    {
        return (m_ifForm == IfForm::If) || (m_ifForm == IfForm::IfElse);
    }

    bool IsIfElse() const
    {
        return m_ifForm == IfForm::IfElse;
    }

    bool IsIfInner() const
    {
        return m_ifForm == IfForm::IfInner;
    }

    unsigned ElseIndex() const
    {
        assert(IsIfElse());
        return m_elseIndex;
    }

    static bool CanFallThroughElse(ArrayStack<WasmInterval*>& activeIntervals, unsigned nextIndex, unsigned targetIndex)
    {
        int const height = activeIntervals.Height();
        for (int i = 0; i < height; i++)
        {
            const WasmInterval* const interval = activeIntervals.Top(i);
            if (interval->End() == nextIndex)
            {
                // Try and exnref wrapper ends emit code that fall-through would hit before `else`.
                if (interval->IsTry() || interval->IsExnRefWrapper())
                {
                    return false;
                }
                continue;
            }

            return interval->IsIfElse() && (interval->ElseIndex() == nextIndex) && (interval->End() == targetIndex);
        }

        return false;
    }

    void SetIf()
    {
        assert(IsBlock() && !IsExnRefWrapper() && (m_ifForm == IfForm::None));
        m_ifForm = IfForm::If;
    }

    void SetIfElse(unsigned elseIndex)
    {
        assert(IsBlock() && !IsExnRefWrapper() && (m_ifForm == IfForm::None));
        m_ifForm    = IfForm::IfElse;
        m_elseIndex = elseIndex;
    }

    void SetIfInner()
    {
        assert(IsBlock() && !IsExnRefWrapper() && (m_ifForm == IfForm::None));
        m_ifForm = IfForm::IfInner;
    }

    void SetChain(WasmInterval* c)
    {
        m_chain       = c;
        c->m_chainEnd = max(c->m_chainEnd, m_chainEnd);
    }

    static WasmInterval* NewBlock(Compiler* comp, BasicBlock* start, BasicBlock* end)
    {
        WasmInterval* result =
            new (comp, CMK_WasmCfgLowering) WasmInterval(start->bbPreorderNum, end->bbPreorderNum, Kind::Block);
        return result;
    }

    static WasmInterval* NewLoop(Compiler* comp, BasicBlock* start, BasicBlock* end)
    {
        WasmInterval* result =
            new (comp, CMK_WasmCfgLowering) WasmInterval(start->bbPreorderNum, end->bbPreorderNum, Kind::Loop);
        return result;
    }

    static WasmInterval* NewTry(Compiler* comp, BasicBlock* start, BasicBlock* end)
    {
        WasmInterval* result =
            new (comp, CMK_WasmCfgLowering) WasmInterval(start->bbPreorderNum, end->bbPreorderNum, Kind::Try);
        return result;
    }

    // Construct the [exnref]-result wrapper paired with a TRY.
    //
    static WasmInterval* NewExnRefWrapper(Compiler* comp, BasicBlock* start, BasicBlock* end)
    {
        WasmInterval* result =
            new (comp, CMK_WasmCfgLowering) WasmInterval(start->bbPreorderNum, end->bbPreorderNum, Kind::Block);
        result->m_isExnRefWrapper = true;
        return result;
    }
#ifdef DEBUG
    void Dump(bool chainExtent = false)
    {
        printf("[%03u,%03u]", m_start, chainExtent ? m_chainEnd : m_end);

        if (!chainExtent)
        {
            if (m_kind == Kind::Loop)
            {
                printf("L");
            }
            else if (m_kind == Kind::Try)
            {
                printf("T");
            }
            else if (m_isExnRefWrapper)
            {
                printf("X");
            }
            else if (m_ifForm == IfForm::If)
            {
                printf("I");
            }
            else if (m_ifForm == IfForm::IfElse)
            {
                printf("IE(else %03u)", m_elseIndex);
            }
            else if (m_ifForm == IfForm::IfInner)
            {
                printf("II");
            }
        }

        if (m_chain != this)
        {
            printf(" --> ");
            m_chain->Dump(true);
        }
        else
        {
            printf("\n");
        }
    }

    const char* KindString() const
    {
        switch (m_kind)
        {
            case Kind::Block:
                if (m_isExnRefWrapper)
                {
                    return "ExnRefWrapper";
                }
                switch (m_ifForm)
                {
                    case IfForm::If:
                        return "If";
                    case IfForm::IfElse:
                        return "IfElse";
                    case IfForm::IfInner:
                        return "IfInner";
                    default:
                        return "Block";
                }
            case Kind::Loop:
                return "Loop";
            case Kind::Try:
                return "Try";
            default:
                return "??";
        }
    }
#endif
};

//------------------------------------------------------------------------------
// FgWasm: Wasm-specific flow graph methods
//
class FgWasm
{
private:

    Compiler*         m_comp;
    unsigned          m_sccNum;
    FlowGraphDfsTree* m_dfsTree;
    BitVecTraits      m_traits;

public:

    FgWasm(Compiler* comp)
        : m_comp(comp)
        , m_sccNum(0)
        , m_dfsTree(nullptr)
        , m_traits(0, nullptr)
    {
    }

    Compiler* Comp() const
    {
        return m_comp;
    }

    unsigned GetNextSccNum()
    {
        return m_sccNum++;
    }

    FlowGraphDfsTree* GetDfsTree() const
    {
        return m_dfsTree;
    }

    void SetDfsAndTraits(FlowGraphDfsTree* dfsTree)
    {
        assert(m_dfsTree == nullptr);
        m_dfsTree = dfsTree;
        m_traits  = m_dfsTree->PostOrderTraits();
    }

    BitVecTraits* GetTraits()
    {
        return &m_traits;
    }

    typedef JitHashTable<BasicBlock*, JitPtrKeyFuncs<BasicBlock>, Scc*> SccMap;

    template <typename TFunc>
    static BasicBlockVisit VisitWasmSuccs(Compiler* comp, BasicBlock* block, TFunc func, bool useProfile = false);

    template <typename VisitPreorder, typename VisitPostorder, typename VisitEdge, const bool useProfile = false>
    unsigned WasmRunSubgraphDfs(VisitPreorder  visitPreorder,
                                VisitPostorder visitPostorder,
                                VisitEdge      visitEdge,
                                BitVec&        subgraph);

    FlowGraphDfsTree* WasmDfs(bool& hasBlocksOnlyReachableViaEH);

    void WasmFindSccs(ArrayStack<Scc*>& sccs);

    void WasmFindSccsCore(BitVec& subset, ArrayStack<Scc*>& sccs, BasicBlock** postorder, unsigned postorderCount);

    void AssignBlockToScc(BasicBlock* block, BasicBlock* root, BitVec& subset, ArrayStack<Scc*>& sccs, SccMap& map);

    bool WasmTransformSccs(ArrayStack<Scc*>& sccs);
};

#define RETURN_ON_ABORT(expr)                                                                                          \
    if (expr == BasicBlockVisit::Abort)                                                                                \
    {                                                                                                                  \
        return BasicBlockVisit::Abort;                                                                                 \
    }

//------------------------------------------------------------------------------
// VisitWasmSuccs: Visit Wasm successors of this block.
//
// Arguments:
//   comp       - Compiler instance
//   block      - BasicBlock to visit
//   func       - Callback
//   useProfile - visit BBJ_COND successors in increasing likelihood order
//
// Returns:
//   Whether or not the visiting was aborted.
//
// Notes:
//
//  An enumerator of a block's successors for Wasm control flow code gen. Does not
//  consider exceptional successors or successors that require runtime intervention
//  (eg funclet returns).
//
// For method and funclet entries we add any "ACD" blocks as successors before the
// true successors. This ensures the ACD blocks end up at the end of the funclet
// region, and that we create proper Wasm blocks so we can branch to them from
// anywhere within the method region or funclet region.
//
template <typename TFunc>
BasicBlockVisit FgWasm::VisitWasmSuccs(Compiler* comp, BasicBlock* block, TFunc func, bool useProfile)
{

    // True if this block is a try entry or a try side-entry.
    //
    auto isGeneralizedTryEntry = [comp](BasicBlock* block) -> bool {
        EHblkDsc* const ehDsc = comp->ehGetBlockTryDsc(block);

        if (ehDsc == nullptr)
        {
            return false;
        }

        if (comp->bbIsTryBeg(block))
        {
            return true;
        }

        for (BasicBlock* const blockPred : block->PredBlocks())
        {
            if (blockPred->HasAnyFlag(BBF_ASYNC_RESUMPTION | BBF_CATCH_RESUMPTION))
            {
                return true;
            }
        }

        return false;
    };

    // Special case throw helper blocks that are not yet connected in the flow graph.
    //
    Compiler::AddCodeDscMap* const acdMap = comp->fgGetAddCodeDscMap();
    if (acdMap != nullptr)
    {
        const bool isTrySideEntry = isGeneralizedTryEntry(block);

        // Behave as if these blocks have edges from their respective region entry blocks.
        //
        if ((block == comp->fgFirstBB) || comp->bbIsFuncletBeg(block) || isTrySideEntry)
        {
            Compiler::AcdKeyDesignator dsg;
            const unsigned             blockData = comp->bbThrowIndex(block, &dsg);

            for (const Compiler::AddCodeDscKey& key : Compiler::AddCodeDscMap::KeyIteration(acdMap))
            {
                const unsigned acdData = key.Data();
                bool           matches = (acdData == blockData);

                if (!matches && isTrySideEntry && (key.Designator() == Compiler::AcdKeyDesignator::KD_TRY))
                {
                    // Also add edges from all enclosing try regions
                    matches = comp->bbInTryRegions(key.RegionIndex(), block);
                }

                if (matches)
                {
                    // This ACD refers to a throw helper block in this or an enclosed try region.
                    // Make the throw helper block a successor of the try entry.
                    //
                    Compiler::AddCodeDsc* acd = nullptr;
                    acdMap->Lookup(key, &acd);

                    // We only need to consider used ACDs... we may have demanded throw helpers that are not needed.
                    //
                    if (acd->acdUsed)
                    {
                        // bbThrowIndex / bbInTryRegions are purely lexical tests, so a match can
                        // name a throw helper that lives in a different function region (funclet)
                        // than this side-entry -- e.g. a main-method helper for an outer try whose
                        // handler funclet merely nests inside that try. Attaching it here would pull
                        // the helper into this funclet's layout, interleaving it with funclet blocks
                        // and corrupting the emitted wasm. Only attach when the helper and the
                        // side-entry share the same function region.
                        //
                        if (comp->bbIsInSameFunclet(block, acd->acdDstBlk))
                        {
                            RETURN_ON_ABORT(func(acd->acdDstBlk));
                        }
                    }
                }
            }
        }
    }

    // Inject any unreachable in-try blocks as successors of the try entry, so
    // wasm DFS visits them and the layout pass keeps them inside the try region.
    //
    if (comp->bbIsTryBeg(block) && (comp->fgTryRegions != nullptr))
    {
        FlowGraphTryRegion* const region = comp->fgTryRegions->GetTryRegionByHeader(block);
        if (region != nullptr)
        {
            for (BasicBlock* const tb : region->UnreachableBlocks())
            {
                RETURN_ON_ABORT(func(tb));
            }
        }
    }

    switch (block->GetKind())
    {
            // Funclet returns have no successors
            //
        case BBJ_EHFINALLYRET:
        case BBJ_EHCATCHRET:
        case BBJ_EHFILTERRET:
        case BBJ_LEAVE:
        case BBJ_THROW:
        case BBJ_RETURN:
        case BBJ_EHFAULTRET:
            break;

        case BBJ_CALLFINALLY:
            if (block->isBBCallFinallyPair())
            {
                RETURN_ON_ABORT(func(block->Next()));
            }

            break;

        case BBJ_CALLFINALLYRET:
        case BBJ_ALWAYS:
            RETURN_ON_ABORT(func(block->GetTarget()));
            break;

        case BBJ_COND:
            if (block->TrueEdgeIs(block->GetFalseEdge()))
            {
                RETURN_ON_ABORT(func(block->GetFalseTarget()));
            }
            else if (useProfile && (block->GetTrueEdge()->getLikelihood() < block->GetFalseEdge()->getLikelihood()))
            {
                // When building an RPO-based block layout, we want to visit the unlikely successor first
                // so that in the DFS computation, the likely successor will be processed right before this block,
                // meaning the RPO-based layout will enable fall-through into the likely successor.
                //
                RETURN_ON_ABORT(func(block->GetTrueTarget()));
                RETURN_ON_ABORT(func(block->GetFalseTarget()));
            }
            else
            {
                RETURN_ON_ABORT(func(block->GetFalseTarget()));
                RETURN_ON_ABORT(func(block->GetTrueTarget()));
            }

            break;

        case BBJ_SWITCH:
        {
            BBswtDesc* const desc      = block->GetSwitchTargets();
            unsigned const   succCount = desc->GetSuccCount();

            for (unsigned i = 0; i < succCount; i++)
            {
                RETURN_ON_ABORT(func(desc->GetSucc(i)->getDestinationBlock()));
            }

            break;
        }

        default:
            unreached();
    }

    // Try regions are single-entry by the time the wasm DFS runs (see
    // Compiler::fgWasmRepairTryEntries), so no pseudo-successors are needed here.
    //
    return BasicBlockVisit::Continue;
}

#undef RETURN_ON_ABORT

//------------------------------------------------------------------------
// WasmRunSubgraphDfs: Run DFS over a subgraph of the flow graph.
//
// Type parameters:
//   VisitPreorder  - Functor type that takes a BasicBlock* and its preorder number
//   VisitPostorder - Functor type that takes a BasicBlock* and its postorder number
//   VisitEdge      - Functor type that takes two BasicBlock*.
//   useProfile     - If true, determines order of successors visited using profile data
//
// Parameters:
//   comp           - Compiler instance
//   visitPreorder  - Functor to visit block in its preorder
//   visitPostorder - Functor to visit block in its postorder
//   visitEdge      - Functor to visit an edge. Called after visitPreorder (if
//                    this is the first time the successor is seen).
//   subgraphBlocks - bitvector (in postorder num space) identifying the subgraph
//
// Returns:
//   Number of blocks visited.
//
// Notes:
//   Uses block post order numbers.
//   So, visitors must not clobber these numbers.
//
// TODO:
//   Encapsulate subgraph as functor...?
//
template <typename VisitPreorder, typename VisitPostorder, typename VisitEdge, const bool useProfile /* = false */>
unsigned FgWasm::WasmRunSubgraphDfs(VisitPreorder  visitPreorder,
                                    VisitPostorder visitPostorder,
                                    VisitEdge      visitEdge,
                                    BitVec&        subgraph)
{
    JITDUMP("Running Wasm subgraph DFS on %u blocks\n", BitVecOps::Count(&m_traits, subgraph));

    // We should have a wasm DFS for the entire method
    //
    assert(m_dfsTree->IsForWasm());

    BitVec          visited(BitVecOps::MakeEmpty(&m_traits));
    unsigned        preOrderIndex  = 0;
    unsigned        postOrderIndex = 0;
    Compiler* const comp           = Comp();

    ArrayStack<WasmSuccessorEnumerator> blocks(comp->getAllocator(CMK_WasmSccTransform));

    auto dfsFrom = [&](BasicBlock* firstBB) {
        BitVecOps::AddElemD(&m_traits, visited, firstBB->bbPostorderNum);
        blocks.Emplace(comp, firstBB, useProfile);
        JITDUMP(" visiting " FMT_BB "\n", firstBB->bbNum);
        visitPreorder(firstBB, preOrderIndex++);

        while (!blocks.Empty())
        {
            BasicBlock* const block = blocks.TopRef().Block();
            BasicBlock* const succ  = blocks.TopRef().NextSuccessor();

            if (succ != nullptr)
            {
                if (BitVecOps::IsMember(&m_traits, subgraph, succ->bbPostorderNum))
                {
                    if (BitVecOps::TryAddElemD(&m_traits, visited, succ->bbPostorderNum))
                    {
                        blocks.Emplace(comp, succ, useProfile);
                        visitPreorder(succ, preOrderIndex++);
                    }

                    visitEdge(block, succ);
                }

                continue;
            }

            blocks.Pop();
            visitPostorder(block, postOrderIndex++);
        }
    };

    // Find the subgraph entry blocks (blocks that have no pred, or a pred not in the subgraph).
    //
    ArrayStack<BasicBlock*> entries(comp->getAllocator(CMK_WasmSccTransform));

    unsigned        poNum = 0;
    BitVecOps::Iter iterator(&m_traits, subgraph);
    while (iterator.NextElem(&poNum))
    {
        BasicBlock* const block   = m_dfsTree->GetPostOrder(poNum);
        bool              hasPred = false;
        for (BasicBlock* const pred : block->PredBlocks())
        {
            hasPred = true;
            if (!BitVecOps::IsMember(&m_traits, subgraph, pred->bbPostorderNum))
            {
                JITDUMP(FMT_BB " is subgraph entry\n", block->bbNum);
                entries.Emplace(block);
            }
        }

        if (!hasPred)
        {
            JITDUMP(FMT_BB " is an isolated subgraph entry\n", block->bbNum);
            entries.Emplace(block);
        }
    }

    // Kick off a DFS from each unvisited entry
    //
    while (entries.Height() > 0)
    {
        BasicBlock* const block = entries.Pop();

        if (!BitVecOps::IsMember(&m_traits, visited, block->bbPostorderNum))
        {
            dfsFrom(block);
        }
    }

    assert(preOrderIndex == postOrderIndex);
    return preOrderIndex;
}

#endif // FGWASM_H
