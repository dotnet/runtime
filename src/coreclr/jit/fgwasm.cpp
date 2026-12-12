// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "jitpch.h"
#ifdef _MSC_VER
#pragma hdrstop
#endif

#include "fgwasm.h"
#include "algorithm.h"
#include "lower.h" // for LowerRange()

//------------------------------------------------------------------------
//  WasmSuccessorEnumerator: Construct an instance of the enumerator.
//
//  Arguments:
//     comp       - Compiler instance
//     block      - The block whose successors are to be iterated
//     useProfile - If true, determines the order of successors visited using profile data
//
WasmSuccessorEnumerator::WasmSuccessorEnumerator(Compiler* comp, BasicBlock* block, const bool useProfile /* = false */)
    : m_block(block)
{
    m_numSuccs = 0;
    FgWasm::VisitWasmSuccs(
        comp, block,
        [this](BasicBlock* succ) {
        if (m_numSuccs < ArrLen(m_successors))
        {
            m_successors[m_numSuccs] = succ;
        }

        m_numSuccs++;
        return BasicBlockVisit::Continue;
    },
        useProfile);

    if (m_numSuccs > ArrLen(m_successors))
    {
        m_pSuccessors = new (comp, CMK_WasmCfgLowering) BasicBlock*[m_numSuccs];

        unsigned numSuccs = 0;
        FgWasm::VisitWasmSuccs(
            comp, block,
            [this, &numSuccs](BasicBlock* succ) {
            assert(numSuccs < m_numSuccs);
            m_pSuccessors[numSuccs++] = succ;
            return BasicBlockVisit::Continue;
        },
            useProfile);

        assert(numSuccs == m_numSuccs);
    }
}

//------------------------------------------------------------------------
// WasmDfs: run depth first search for wasm control flow codegen
//
// Arguments:
//   hasBlocksOnlyReachableViaEH - [out] set to true if there are non-funclet
//     blocks only reachable via EH
//
// Returns:
//   dfs tree
//
// Notes:
//   Does not follow exceptional or "runtime" flow. Funclets are
//   all considered reachable and are disjoint regions in the tree.
//
//   Invalidates any existing DFS, because we use the numbering
//   slots on BasicBlocks.
//
//   Special cases try/catch regions with multiple entries, so
//   that these entries look like they have the enclosing try
//   region header as a successor.
//
FlowGraphDfsTree* FgWasm::WasmDfs(bool& hasBlocksOnlyReachableViaEH)
{
    Compiler* const comp = Comp();
    comp->fgInvalidateDfsTree();

    // If we have EH, build the try region structure.
    //
    if (comp->compHndBBtabCount > 0)
    {
        FlowGraphTryRegions* tryRegions = FlowGraphTryRegions::Build(comp, /* dfs */ nullptr);
        comp->fgTryRegions              = tryRegions;
    }

    BasicBlock** postOrder = new (comp, CMK_WasmCfgLowering) BasicBlock*[comp->fgBBcount];
    bool         hasCycle  = false;

    auto visitPreorder = [](BasicBlock* block, unsigned preorderNum) {
        block->bbPreorderNum  = preorderNum;
        block->bbPostorderNum = UINT_MAX;
    };

    auto visitPostorder = [=](BasicBlock* block, unsigned postorderNum) {
        block->bbPostorderNum = postorderNum;
        assert(postorderNum < comp->fgBBcount);
        postOrder[postorderNum] = block;
    };

    auto visitEdge = [&hasCycle](BasicBlock* block, BasicBlock* succ) {
        // Check if block -> succ is a backedge, in which case the flow
        // graph has a cycle.
        if ((succ->bbPreorderNum <= block->bbPreorderNum) && (succ->bbPostorderNum == UINT_MAX))
        {
            hasCycle = true;
        }
    };

    jitstd::vector<BasicBlock*> entryBlocks(comp->getAllocator(CMK_WasmCfgLowering));

    // We can ignore OSR/genReturnBB "entries"
    //
    assert(comp->fgEntryBB == nullptr);
    assert(comp->fgGlobalMorphDone);

    JITDUMP("Determining Wasm DFS entry points\n");

    // All funclets are entries. For now finallys are funclets.
    // We walk from outer->inner order, so that for mutual protect trys
    // the "first" handler is visited last and ends up earlier in RPO.
    //
    for (int XTnum = comp->compHndBBtabCount - 1; XTnum >= 0; XTnum--)
    {
        EHblkDsc* const ehDsc = &comp->compHndBBtab[XTnum];

        JITDUMP(FMT_BB " is handler entry\n", ehDsc->ebdHndBeg->bbNum);
        entryBlocks.push_back(ehDsc->ebdHndBeg);
        if (ehDsc->HasFilter())
        {
            JITDUMP(FMT_BB " is filter entry\n", ehDsc->ebdFilter->bbNum);
            entryBlocks.push_back(ehDsc->ebdFilter);
        }
    }

    // Sort handler entries by funclet index (descending), so
    // that RPO and funclet emission order agree.
    //
    jitstd::sort(entryBlocks.begin(), entryBlocks.end(), [comp](BasicBlock* a, BasicBlock* b) {
        return comp->funGetFuncIdx(a) > comp->funGetFuncIdx(b);
    });

    // Also look for any non-funclet entry block that is only reachable EH.
    // These should have been connected up to special Wasm switches by fgWasmEhFlow.
    // If not, something is wrong.
    //
    hasBlocksOnlyReachableViaEH = false;

    for (BasicBlock* const block : comp->Blocks())
    {
        if (comp->bbIsFuncletBeg(block))
        {
            continue;
        }

        bool onlyHasEHPreds = true;
        bool hasPreds       = false;
        for (BasicBlock* const pred : block->PredBlocks())
        {
            hasPreds = true;

            if (pred->KindIs(BBJ_EHCATCHRET, BBJ_EHFILTERRET, BBJ_EHFAULTRET))
            {
                continue;
            }

            onlyHasEHPreds = false;
            break;
        }

        // Blocks with no preds...?
        //
        if (hasPreds && onlyHasEHPreds)
        {
            JITDUMP(FMT_BB " is only reachable via EH\n", block->bbNum);
            entryBlocks.push_back(block);
            hasBlocksOnlyReachableViaEH = true;
        }
    }

    // Main entry is an entry. Add it last so it ends up first in the RPO.
    //
    JITDUMP(FMT_BB " is method entry\n", comp->fgFirstBB->bbNum);
    entryBlocks.push_back(comp->fgFirstBB);

    JITDUMP("Running Wasm DFS\n");
    JITDUMP("Entry blocks: ");
    for (BasicBlock* const entry : entryBlocks)
    {
        JITDUMP(" " FMT_BB, entry->bbNum);
    }
    JITDUMP("\n");

    unsigned numBlocks =
        comp->fgRunDfs<WasmSuccessorEnumerator, decltype(visitPreorder), decltype(visitPostorder), decltype(visitEdge),
                       /* useProfile */ true>(visitPreorder, visitPostorder, visitEdge, entryBlocks);

    // Build the dfs and traits
    //
    FlowGraphDfsTree* dfsTree = new (comp, CMK_WasmCfgLowering)
        FlowGraphDfsTree(comp, postOrder, numBlocks, hasCycle, /* useProfile */ true, /* forWasm */ true);

    return dfsTree;
}

//------------------------------------------------------------------------
//  Scc: Strongly Connected Component (in a flow graph)
//
// Notes:
//   Includes "nested" Sccs that are Sccs fully within the extent of the
//   current Scc that do not include Scc entry nodes
//
class Scc
{
private:

    FgWasm*              m_fgWasm;
    Compiler*            m_compiler;
    FlowGraphDfsTree*    m_dfsTree;
    BitVecTraits*        m_traits;
    BitVec               m_blocks;
    BitVec               m_entries;
    jitstd::vector<Scc*> m_nested;
    BasicBlock*          m_tryEntry;
    unsigned             m_numIrr;

    // lowest common ancestor try index + 1, or 0 if method region
    unsigned m_enclosingTryIndex;
    // lowest common ancestor handler index + 1, or 0 if method region
    unsigned m_enclosingHndIndex;
    // total weight of all entry blocks
    weight_t m_entryWeight;
    // scc number
    unsigned m_num;

public:

    // Factor out traits? Parent links?
    //
    Scc(FgWasm* fgWasm, BasicBlock* block)
        : m_fgWasm(fgWasm)
        , m_compiler(fgWasm->Comp())
        , m_dfsTree(fgWasm->GetDfsTree())
        , m_traits(fgWasm->GetTraits())
        , m_blocks(BitVecOps::UninitVal())
        , m_entries(BitVecOps::UninitVal())
        , m_nested(fgWasm->Comp()->getAllocator(CMK_WasmSccTransform))
        , m_tryEntry(nullptr)
        , m_numIrr(0)
        , m_enclosingTryIndex(0)
        , m_enclosingHndIndex(0)
        , m_entryWeight(0)
        , m_num(fgWasm->GetNextSccNum())
    {
        m_blocks  = BitVecOps::MakeEmpty(m_traits);
        m_entries = BitVecOps::MakeEmpty(m_traits);
        Add(block);
    }

    void Add(BasicBlock* block)
    {
        BitVecOps::AddElemD(m_traits, m_blocks, block->bbPostorderNum);
    }

    void Finalize()
    {
        ComputeEntries();
        FindNested();
    }

    bool IsWasmTryCatch(BasicBlock* block)
    {
        assert(m_compiler->bbIsTryBeg(block));
        GenTree* const lastNode = block->GetLastLIRNode();
        return ((lastNode != nullptr) && lastNode->OperIs(GT_WASM_JEXCEPT));
    }

    void ComputeEntries()
    {
        JITDUMP("Scc %u has %u blocks\n", m_num, BitVecOps::Count(m_traits, m_blocks));

        BitVecOps::Iter iterator(m_traits, m_blocks);
        unsigned int    poNum;
        bool            isFirstEntry = true;

        while (iterator.NextElem(&poNum))
        {
            BasicBlock* const block = m_dfsTree->GetPostOrder(poNum);

            // cfpt's cannot be scc entries
            //
            if (block->isBBCallFinallyPairTail())
            {
                continue;
            }

            bool isEntry = false;

            for (BasicBlock* pred : block->PredBlocks())
            {
                if (pred->KindIs(BBJ_EHCATCHRET, BBJ_EHFILTERRET, BBJ_EHFAULTRET))
                {
                    // Ignore EHCATCHRET preds (requires exceptional flow)
                    continue;
                }

                if (BitVecOps::IsMember(m_traits, m_blocks, pred->bbPostorderNum))
                {
                    // Pred is in the scc, so not an entry edge
                    continue;
                }

                if (BitVecOps::TryAddElemD(m_traits, m_entries, block->bbPostorderNum))
                {
                    JITDUMP(FMT_BB " is scc %u entry via " FMT_BB "\n", block->bbNum, m_num, pred->bbNum);
                    isEntry = true;

                    m_entryWeight += block->bbWeight;

                    if (isFirstEntry)
                    {
                        m_enclosingTryIndex = block->bbTryIndex;
                        m_enclosingHndIndex = block->bbHndIndex;
                        isFirstEntry        = false;
                    }
                    else
                    {
                        // We expect all Scc headers to be in the same handler region
                        assert(m_enclosingHndIndex == block->bbHndIndex);

                        // But possibly different try regions
                        m_enclosingTryIndex = m_compiler->bbFindInnermostCommonTryRegion(m_enclosingTryIndex, block);
                    }

                    // Dispatch through try entries is more complex.
                    // So limit what we handle; at most one SCC entry
                    // is also a try entry.
                    //
                    if (m_compiler->bbIsTryBeg(block))
                    {
                        if (m_tryEntry == nullptr)
                        {
                            m_tryEntry = block;
                        }
                        else
                        {
                            JITDUMP("Multiple try entries in SCC %u entry set\n", m_num);
                            // Multiple try entries in an SCC is currently not supported. These cases appear to be
                            // relatively rare, and it would potentially require some fairly complex additional handling
                            // to support them.
                            IMPL_LIMITATION("Wasm SCC with multiple try entry headers");
                        }
                    }
                }
            }
        }

        JITDUMPEXEC(Dump());
    }

    unsigned NumEntries()
    {
        return BitVecOps::Count(m_traits, m_entries);
    }

    unsigned NumBlocks()
    {
        return BitVecOps::Count(m_traits, m_blocks);
    }

    BitVec InternalBlocks()
    {
        return BitVecOps::Diff(m_traits, m_blocks, m_entries);
    }

    bool IsIrr()
    {
        return NumEntries() > 1;
    }

    unsigned NumIrr()
    {
        m_numIrr = IsIrr();

        for (Scc* nested : m_nested)
        {
            m_numIrr += nested->NumIrr();
        }

        return m_numIrr;
    }

    // Weight of all the flow into entry blocks
    //
    weight_t TotalEntryWeight()
    {
        return m_entryWeight;
    }

#ifdef DEBUG
    void Dump(int indent = 0)
    {
        BitVecOps::Iter iterator(m_traits, m_blocks);
        unsigned int    poNum;
        bool            first = true;
        while (iterator.NextElem(&poNum))
        {
            if (first)
            {
                printf("%*c", indent, ' ');

                if (NumEntries() > 1)
                {
                    printf("[irrd (%u)] ", NumBlocks());
                }
                else
                {
                    printf("[loop (%u)] ", NumBlocks());
                }
            }
            else
            {
                printf(", ");
            }
            first = false;

            BasicBlock* const block   = m_dfsTree->GetPostOrder(poNum);
            bool              isEntry = BitVecOps::IsMember(m_traits, m_entries, poNum);
            printf(FMT_BB "%s", block->bbNum, isEntry ? "e" : "");
        }
        printf("\n");
    }

    void DumpDot()
    {
        printf("digraph SCC_%u {\n", m_num);
        BitVecOps::Iter iterator(m_traits, m_blocks);
        unsigned int    poNum;
        while (iterator.NextElem(&poNum))
        {
            BasicBlock* const block   = m_dfsTree->GetPostOrder(poNum);
            bool              isEntry = BitVecOps::IsMember(m_traits, m_entries, poNum);

            printf(FMT_BB "%s;", block->bbNum, isEntry ? " [style=filled]" : "");

            // Show entry edges
            //
            if (isEntry)
            {
                for (BasicBlock* pred : block->PredBlocks())
                {
                    if (pred->KindIs(BBJ_EHCATCHRET, BBJ_EHFILTERRET, BBJ_EHFAULTRET))
                    {
                        // Ignore EHCATCHRET preds (requires exceptional flow)
                        continue;
                    }

                    if (BitVecOps::IsMember(m_traits, m_blocks, pred->bbPostorderNum))
                    {
                        // Pred is in the scc, so not an entry edge
                        continue;
                    }

                    printf(FMT_BB " -> " FMT_BB ";\n", pred->bbNum, block->bbNum);
                }
            }

            WasmSuccessorEnumerator successors(m_compiler, block, /* useProfile */ true);
            for (BasicBlock* const succ : successors)
            {
                printf(FMT_BB " -> " FMT_BB ";\n", block->bbNum, succ->bbNum);
            }
        }
        printf("}\n");
    }

    void DumpAll(int indent = 0)
    {
        Dump(indent);

        for (Scc* child : m_nested)
        {
            child->DumpAll(indent + 3);
        }
    }
#endif // DEBUG

    void FindNested()
    {
        unsigned entryCount = BitVecOps::Count(m_traits, m_entries);
        assert(entryCount > 0);

        BitVec   nestedBlocks = InternalBlocks();
        unsigned nestedCount  = BitVecOps::Count(m_traits, nestedBlocks);

        // Only entries
        if (nestedCount == 0) // < 2...?
        {
            return;
        }

        JITDUMP("Scc %u  has %u non-entry blocks. Scc Graph:\n", m_num, nestedCount);
        JITDUMPEXEC(DumpDot());
        JITDUMP("\nLooking for nested SCCs in SCC %u\n", m_num);

        // Build a new postorder for the nested blocks
        //
        BasicBlock** postOrder = new (m_compiler, CMK_WasmSccTransform) BasicBlock*[nestedCount];

        auto visitPreorder = [](BasicBlock* block, unsigned preorderNum) {};

        auto visitPostorder = [&postOrder](BasicBlock* block, unsigned postorderNum) {
            postOrder[postorderNum] = block;
        };

        auto visitEdge = [](BasicBlock* block, BasicBlock* succ) {};

#ifdef DEBUG
        // Dump subgraph as dot
        //
        if (m_compiler->verbose)
        {
            JITDUMP("digraph scc_%u_nested_subgraph%u {\n", m_num, nestedCount);
            BitVecOps::Iter iterator(m_traits, nestedBlocks);
            unsigned int    poNum;
            while (iterator.NextElem(&poNum))
            {
                BasicBlock* const block = m_dfsTree->GetPostOrder(poNum);

                JITDUMP(FMT_BB ";\n", block->bbNum);

                WasmSuccessorEnumerator successors(m_compiler, block, /* useProfile */ true);
                for (BasicBlock* const succ : successors)
                {
                    JITDUMP(FMT_BB " -> " FMT_BB ";\n", block->bbNum, succ->bbNum);
                }
            }

            JITDUMP("}\n");
        }
#endif

        unsigned numBlocks =
            m_fgWasm->WasmRunSubgraphDfs<decltype(visitPreorder), decltype(visitPostorder), decltype(visitEdge),
                                         /* useProfile */ true>(visitPreorder, visitPostorder, visitEdge, nestedBlocks);

        if (numBlocks != nestedCount)
        {
            JITDUMP("Eh? numBlocks %u nestedCount %u\n", numBlocks, nestedCount);
        }
        assert(numBlocks == nestedCount);

        // Use that to find the nested Sccs
        //
        ArrayStack<Scc*> nestedSccs(m_compiler->getAllocator(CMK_WasmSccTransform));
        m_fgWasm->WasmFindSccsCore(nestedBlocks, nestedSccs, postOrder, nestedCount);

        const unsigned nNested = nestedSccs.Height();

        if (nNested == 0)
        {
            return;
        }

        for (unsigned i = 0; i < nNested; i++)
        {
            Scc* const nestedScc = nestedSccs.Bottom(i);
            m_nested.push_back(nestedScc);
        }

        JITDUMP("\n <-- nested in Scc %u... \n", m_num);
    }

    unsigned EnclosingTryIndex()
    {
        return m_enclosingTryIndex;
    }

    unsigned EnclosingHndIndex()
    {
        return m_enclosingHndIndex;
    }

    BasicBlock* TryHeader() const
    {
        return m_tryEntry;
    }

    //-----------------------------------------------------------------------------
    // TransformViaSwitchDispatch: modify Scc into a reducible loop
    //
    // Notes:
    //
    //   A multi-entry Scc is modified as follows:
    //   * each Scc header block (header) is given an integer index (header number)
    //   * a new BBJ_SWITCH header block (dispatcher) is created
    //   * a new control local (controlVarNum) is allocated.
    //   * each flow edge that targets one of the headers is split(**)
    //   * In the split block the control var is assigned the target header's number
    //   * Flow from the split block is modified to flow to the dispatcher
    //   * The switch in the dispatcher transfers control to the headers based on on the control var value.
    //
    //   ** if we have an edge pred->header such that pred has no other successors
    //      we hoist the assignment into pred.
    //
    //   TODO: if the source of an edge to a header is dominated by that header,
    //   the edge can be left as is. (requires dominators)
    //
    bool TransformViaSwitchDispatch()
    {
        bool           modified   = false;
        const unsigned numHeaders = NumEntries();

        if (numHeaders > 1)
        {
            JITDUMP("Transforming Scc via switch dispatch: ");
            JITDUMPEXEC(Dump());

            // We're making changes
            //
            modified = true;

            // Split edges, rewire flow, and add control var assignments
            //
            const unsigned controlVarNum =
                m_compiler->lvaGrabTemp(/* shortLifetime */ false DEBUGARG("Scc control var"));
            LclVarDsc* const controlVarDsc         = m_compiler->lvaGetDesc(controlVarNum);
            controlVarDsc->lvType                  = TYP_INT;
            BasicBlock*                 dispatcher = nullptr;
            BasicBlock*                 tryHeader  = TryHeader();
            FlowEdge** const            succs      = new (m_compiler, CMK_FlowEdge) FlowEdge*[numHeaders];
            FlowEdge** const            cases      = new (m_compiler, CMK_FlowEdge) FlowEdge*[numHeaders];
            CompAllocator               allocator  = m_compiler->getAllocator(CMK_WasmSccTransform);
            jitstd::vector<BasicBlock*> predBlocks(allocator);
            jitstd::vector<unsigned>    predOffsets(allocator);
            unsigned                    headerNumber = 0;
            BitVecOps::Iter             iterator(m_traits, m_entries);
            unsigned int                poHeaderNumber = 0;
            weight_t                    netLikelihood  = 0.0;

            // Snapshot the predecessor blocks before modifying any edges. Redirecting an edge for one
            // header can create a new predecessor of another header, and that new edge must not be
            // transformed as if it had originally targeted the other header.
            //
            while (iterator.NextElem(&poHeaderNumber))
            {
                BasicBlock* const header = m_dfsTree->GetPostOrder(poHeaderNumber);
                predOffsets.push_back(static_cast<unsigned>(predBlocks.size()));

                for (BasicBlock* const pred : header->PredBlocks())
                {
                    predBlocks.push_back(pred);
                }
            }
            predOffsets.push_back(static_cast<unsigned>(predBlocks.size()));

            iterator = BitVecOps::Iter(m_traits, m_entries);

            while (iterator.NextElem(&poHeaderNumber))
            {
                BasicBlock* const header = m_dfsTree->GetPostOrder(poHeaderNumber);
                if (dispatcher == nullptr)
                {
                    // If one of the SCC headers is also a Wasm try entry, the dispatcher must go
                    // inside that try region. Otherwise the dispatcher's case branch to the try
                    // body would enter the try at a non-ebdTryBeg block, which FlowGraphTryRegions::Build
                    // rejects as a "middle-entry".
                    //
                    unsigned    dispatchTryIndex = EnclosingTryIndex();
                    unsigned    dispatchHndIndex = EnclosingHndIndex();
                    BasicBlock* nearBlk          = nullptr;

                    if (tryHeader != nullptr)
                    {
                        dispatchTryIndex = tryHeader->bbTryIndex;
                        dispatchHndIndex = tryHeader->bbHndIndex;
                        nearBlk          = tryHeader;
                    }

                    if ((dispatchTryIndex > 0) || (dispatchHndIndex > 0))
                    {
                        const bool inTry = ((dispatchTryIndex != 0) && (dispatchHndIndex == 0)) ||
                                           (dispatchTryIndex < dispatchHndIndex);
                        if (inTry)
                        {
                            JITDUMP("Dispatch header needs to go in try of EH#%02u ...\n", dispatchTryIndex - 1);
                        }
                        else
                        {
                            JITDUMP("Dispatch header needs to go in handler of EH#%02u ...\n", dispatchHndIndex - 1);
                        }
                    }
                    else
                    {
                        JITDUMP("Dispatch header needs to go in method region\n");
                    }

                    dispatcher = m_compiler->fgNewBBinRegion(BBJ_SWITCH, dispatchTryIndex, dispatchHndIndex, nearBlk);
                    dispatcher->setBBProfileWeight(TotalEntryWeight());
                }

                JITDUMP("\nFixing flow for preds of header " FMT_BB "\n", header->bbNum);

                // Each pred should now target the dispatcher.
                //
                BasicBlock* inboundTarget = dispatcher;

                // With the dispatcher inside the try region, every external pred must enter
                // the try via its ebdTryBeg (the try header) before reaching the dispatcher.
                // For headers other than the try header itself, redirect preds to the try
                // header; the dispatcher then branches back out to the chosen header. When
                // header == tryHeader, inboundTarget == header so no rewrite happens.
                //
                if (tryHeader != nullptr)
                {
                    // The dispatcher (inside the try) can only safely branch to headers in
                    // a try region that encloses the try region. A header in a sibling or
                    // deeper-nested try would force a middle-entry edge on its boundary.
                    //
                    if (header->hasTryIndex() && !m_compiler->bbInTryRegions(header->getTryIndex(), tryHeader))
                    {
                        NYI_WASM("SCC entry header in a try region that does not enclose the try header");
                    }

                    if (header != tryHeader)
                    {
                        JITDUMP("Will route flow to " FMT_BB " via try header " FMT_BB "\n", header->bbNum,
                                tryHeader->bbNum);
                    }
                    inboundTarget = tryHeader;
                }

                weight_t headerWeight = header->bbWeight;

                for (unsigned predIndex = predOffsets[headerNumber]; predIndex < predOffsets[headerNumber + 1];
                     predIndex++)
                {
                    BasicBlock* const pred          = predBlocks[predIndex];
                    BasicBlock*       transferBlock = nullptr;

                    // Processing an earlier header may have removed this original edge.
                    //
                    if (m_compiler->fgGetPredForBlock(header, pred) == nullptr)
                    {
                        continue;
                    }

                    // When the pred source is a BBJ_EHCATCHRET, the edge does not represent real
                    // control flow in Wasm, as any resume from catch flow is captured by the post-try
                    // dispatch block.
                    //
                    if (pred->KindIs(BBJ_EHCATCHRET))
                    {
                        continue;
                    }

                    // Note we can actually sink the control var store into pred if
                    // pred does not also have some other SCC header as a successor.
                    // The assignment may end up partially dead, but likely avoiding a branch
                    // is preferable; the assignment should be cheap.
                    //
                    // For now we just check if the pred has only this header as successor.
                    // We also don't put code into BBJ_CALLFINALLYRET (note that restriction
                    // is perhaps no longer needed).
                    //
                    if (pred->HasTarget() && (pred->GetTarget() == header) && !pred->isBBCallFinallyPairTail())
                    {
                        transferBlock = pred;
                    }
                    else
                    {
                        assert(!pred->KindIs(BBJ_EHCATCHRET, BBJ_EHFAULTRET, BBJ_EHFILTERRET, BBJ_EHFINALLYRET));
                        transferBlock = m_compiler->fgSplitEdge(pred, header);
                    }

                    GenTree* const targetIndex     = m_compiler->gtNewIconNode(headerNumber);
                    GenTree* const storeControlVar = m_compiler->gtNewStoreLclVarNode(controlVarNum, targetIndex);

                    LIR::Range range = LIR::SeqTree(m_compiler, storeControlVar);

                    if (transferBlock->isEmpty())
                    {
                        LIR::AsRange(transferBlock).InsertAtEnd(std::move(range));
                    }
                    else
                    {
                        LIR::InsertBeforeTerminator(transferBlock, std::move(range));
                    }

                    if (inboundTarget != header)
                    {
                        m_compiler->fgReplaceJumpTarget(transferBlock, header, inboundTarget);
                    }
                }

                // The dispatcher will jump to the header, in most cases
                //
                BasicBlock* outboundTarget = header;

                // If the header is a try header, things are more complicated.
                //
                // If this is a wasm try/catch, we already split up the header to be empty
                // except for a JTRUE(GT_WASM_JEXCEPT). So the header's false successor
                // is the original try entry, dispatcher should jump there, and the orignal
                // try entry should instead jump (if false) to the dispatcher.
                //
                // If this is a try but not a wasm try/catch, then split the header, and
                // branch from the head of the split to the dispatcher,
                // and from the dispatcher to the tail of the split.
                //
                if (header == tryHeader)
                {
                    if (IsWasmTryCatch(header))
                    {
                        outboundTarget = tryHeader->GetFalseTarget();
                    }
                    else
                    {
                        outboundTarget = m_compiler->fgSplitBlockAtBeginning(header);
                    }

                    m_compiler->fgReplaceJumpTarget(header, outboundTarget, dispatcher);
                }

                FlowEdge* const dispatchToOutboundTargetEdge = m_compiler->fgAddRefPred(outboundTarget, dispatcher);

                // Since all flow to header now goes through dispatch (or for multi entry try,
                // all flow to dispatch goes through header), we know the likelihood
                // of the dispatch targets. If all profile data is zero just divide evenly.
                //
                if ((headerNumber + 1) == numHeaders)
                {
                    dispatchToOutboundTargetEdge->setLikelihood(max(0.0, (1.0 - netLikelihood)));
                }
                else if (TotalEntryWeight() > 0)
                {
                    dispatchToOutboundTargetEdge->setLikelihood(headerWeight / TotalEntryWeight());
                }
                else
                {
                    dispatchToOutboundTargetEdge->setLikelihood(1.0 / numHeaders);
                }

                netLikelihood += dispatchToOutboundTargetEdge->getLikelihood();

                succs[headerNumber] = dispatchToOutboundTargetEdge;
                cases[headerNumber] = dispatchToOutboundTargetEdge;

                headerNumber++;
            }

            // All entry flow now passes through the try header before reaching the dispatcher.
            if (tryHeader != nullptr)
            {
                tryHeader->setBBProfileWeight(TotalEntryWeight());
            }

            // Create the dispatch switch... really there should be no default but for now we'll have one.
            //
            JITDUMP("\nDispatch header is " FMT_BB "; %u cases\n", dispatcher->bbNum, numHeaders);
            BBswtDesc* const swtDesc =
                new (m_compiler, CMK_BasicBlock) BBswtDesc(succs, numHeaders, cases, numHeaders, true);
            dispatcher->SetSwitch(swtDesc);

            GenTree* const controlVar = m_compiler->gtNewLclvNode(controlVarNum, TYP_INT);
            GenTree* const switchNode = m_compiler->gtNewOperNode(GT_SWITCH, TYP_VOID, controlVar);

            assert(dispatcher->isEmpty());

            LIR::Range range = LIR::SeqTree(m_compiler, switchNode);
            LIR::AsRange(dispatcher).InsertAtEnd(std::move(range));
        }

        // Handle nested Sccs
        //
        for (Scc* const nested : m_nested)
        {
            modified |= nested->TransformViaSwitchDispatch();
        }

        return modified;
    }
};

//-----------------------------------------------------------------------------
// WasmFindSccs: find strongly connected components in the flow graph
//
// Arguments:
//   sccs [out] -- top level Sccs in the flow graph
//
// Returns:
//   true if the flow graph was modified
//
void FgWasm::WasmFindSccs(ArrayStack<Scc*>& sccs)
{
    assert(m_dfsTree->IsForWasm());
    BitVec allBlocks = BitVecOps::MakeFull(&m_traits);
    WasmFindSccsCore(allBlocks, sccs, m_dfsTree->GetPostOrder(), m_dfsTree->GetPostOrderCount());
    unsigned numIrreducible = 0;

    if (sccs.Height() > 0)
    {
        JITDUMP("\n*** Sccs\n");

        for (Scc* const scc : sccs.BottomUpOrder())
        {
            JITDUMPEXEC(scc->DumpAll());

            numIrreducible += scc->NumIrr();
        }
    }
    else
    {
        JITDUMP("\n*** No Sccs\n");
    }

    if (numIrreducible > 0)
    {
        JITDUMP("\n*** %u total Irreducible!\n", numIrreducible);
    }
}

//-----------------------------------------------------------------------------
// WasmFindSccsCore: find strongly connected components in a subgraph
//
// Arguments:
//   subset  - bv describing the subgraph
//   sccs    - [out] collection of Sccs found in this subgraph
//   postorder - array of BasicBlock* in postorder
//   postorderCount - size of the array
//
// Notes:
//   Uses Kosaraju's algorithm: we walk the reverse graph starting
//   from each block in reverse postorder.
//
void FgWasm::WasmFindSccsCore(BitVec& subset, ArrayStack<Scc*>& sccs, BasicBlock** postorder, unsigned postorderCount)
{
    SccMap              map(Comp()->getAllocator(CMK_WasmSccTransform));
    BitVecTraits* const traits = GetTraits();

    // TODO: if we had a BV iter that worked from highest set
    // bit to lowest, we could iterate the subset directly
    // and avoid searching here.
    //
    for (unsigned i = 0; i < postorderCount; i++)
    {
        unsigned const    rpoNum = postorderCount - i - 1;
        BasicBlock* const block  = postorder[rpoNum];

        if (!BitVecOps::IsMember(traits, subset, block->bbPostorderNum))
        {
            continue;
        }

        AssignBlockToScc(block, block, subset, sccs, map);
    }

    for (Scc* const scc : sccs.BottomUpOrder())
    {
        scc->Finalize();
    }
}

//-----------------------------------------------------------------------------
// AssignBlockToScc: assign block to an SCC, then recursively assign its predecessors
//
// Arguments:
//   block   - block to assign
//   root    - root block of the SCC
//   subset  - bv describing the subgraph
//   sccs    - [out] collection of Sccs found in this subgraph
//   map     - map from block to SCC
//
// Notes:
//   Most blocks won't be in an Scc. So initially we map a block to a null entry in the map.
//   If we then get a second block in that Scc, we allocate an Scc instance and add both blocks.
//
//   This does a reverse-graph walk. Consider expressing this non-recursively.
//
void FgWasm::AssignBlockToScc(BasicBlock* block, BasicBlock* root, BitVec& subset, ArrayStack<Scc*>& sccs, SccMap& map)
{
    BitVecTraits* const traits = GetTraits();

    // Ignore blocks not in the subset
    //
    // This might be too restrictive. Consider
    //
    // X -> A; X -> B;
    // A -> B; A -> C;
    // B -> A; B -> B;
    //
    // We find the A,B Scc. Its non-header subset is empty.
    //
    // Thus we fail to find the B self loop "nested" inside.
    //
    // Might need to be: "ignore in-edges from outside the set, or from
    // non-dominated edges in the set...?" So we'd ignore A->B and B->A,
    // but not B->B.
    //
    // However I think we still find all nested Sccs, since those cannot
    // share a header with the outer Scc?
    //
    if (!BitVecOps::IsMember(traits, subset, block->bbPostorderNum))
    {
        return;
    }

    // If we've assigned u an scc, no more work needed.
    //
    if (map.Lookup(block))
    {
        return;
    }

    JITDUMP("Scc-reverse graph: visiting " FMT_BB " with root " FMT_BB "\n", block->bbNum, root->bbNum);

    // Else see if there's an Scc for root
    //
    Scc* scc   = nullptr;
    bool found = map.Lookup(root, &scc);

    if (found)
    {
        assert(block != root);

        if (scc == nullptr)
        {
            // We haven't yet created an SCC object. Now's the time.
            //
            JITDUMP("Root has been visited; forming SCC with root " FMT_BB "\n", root->bbNum);
            scc = new (Comp(), CMK_WasmSccTransform) Scc(this, root);
            map.Set(root, scc, SccMap::SetKind::Overwrite);
            sccs.Push(scc);
        }

        JITDUMP("Adding " FMT_BB " to SCC with root " FMT_BB "\n", block->bbNum, root->bbNum);
        scc->Add(block);
    }

    // Indicate we've visited the block
    //
    map.Set(block, scc);

    // Walk block's preds looking for more Scc members
    //
    // Do not walk back out of a handler
    //
    if (Comp()->bbIsHandlerBeg(block))
    {
        return;
    }

    // Do not walk back into a finally,
    // instead skip to the call finally.
    //
    if (block->isBBCallFinallyPairTail())
    {
        AssignBlockToScc(block->Prev(), root, subset, sccs, map);
        return;
    }

    // Else walk preds...
    //
    for (BasicBlock* const pred : block->PredBlocks())
    {
        // Do not walk back into a catch or filter.
        //
        if (pred->KindIs(BBJ_EHCATCHRET, BBJ_EHFILTERRET, BBJ_EHFAULTRET))
        {
            continue;
        }

        JITDUMP("Scc-reverse graph: walking back from " FMT_BB " to " FMT_BB ", with root " FMT_BB "\n", block->bbNum,
                pred->bbNum, root->bbNum);

        AssignBlockToScc(pred, root, subset, sccs, map);
    }
}

//-----------------------------------------------------------------------------
// WasmTransformSccs: transform SCCs into reducible flow
//
// Arguments:
//   sccs - SCCs to transform
//
// Returns:
//   true if flow was modified (sccs was not empty)
//
// Notes:
//   Currently recurses to handle "nested" sccs before. Might be more sensible
//   to have a flat list of SCCs. If so we should transform these as outer to
//   inner.
//
bool FgWasm::WasmTransformSccs(ArrayStack<Scc*>& sccs)
{
    bool modified = false;

    for (Scc* const scc : sccs.BottomUpOrder())
    {
        modified |= scc->TransformViaSwitchDispatch();
    }

    return modified;
}

//-----------------------------------------------------------------------------
// WasmTryEntryDispatch: describes a try region that needs an entry dispatcher
//
struct WasmTryEntryDispatch
{
    // Header block of the try region (its ebdTryBeg).
    BasicBlock* m_header;

    // The dispatch block created just inside the region.
    BasicBlock* m_dispatcher;

    // The block that normal (non-dispatched) entry into the region should reach.
    BasicBlock* m_normalTarget;
};

typedef JitHashTable<BasicBlock*, JitPtrKeyFuncs<BasicBlock>, unsigned> WasmBlockToIndexMap;

//-----------------------------------------------------------------------------
// fgWasmRepairTryEntries: reshape try regions so that each is entered only via
//   its ebdTryBeg.
//
// Returns:
//   suitable phase status
//
// Notes:
//   Runtime-async resumption and catch resumption can transfer control directly
//   into the middle of a try region. Wasm has no way to express this for try-catches.
//   For generality we fix this for all try regions.
//
//   Each region with side entries gets a dispatch block just inside its header,
//   switching on a control variable that holds a dense index identifying the ultimate
//   target. A side entry edge is redirected to the header of the outermost region it
//   was entering, and the cascade of dispatchers steers control inward, one region at
//   a time, until it reaches the target.
//
//   Normal entry into a region sets the control variable to a sentinel value
//   (initialized on method entry) and so falls into the dispatcher's default case.
//
PhaseStatus Compiler::fgWasmRepairTryEntries()
{
    assert(fgNodeThreading == NodeThreading::LIR);

    // If there's no EH we cannot have EH with side entries.
    //
    if (compHndBBtabCount == 0)
    {
        return PhaseStatus::MODIFIED_NOTHING;
    }

    // Find the side entry edges.
    //
    // For each edge into a try region block, walk the block's enclosing try regions
    // from innermost outward, stopping at the first region that also contains the
    // source. The last walked is the outermost one the edge enters. If the edge does
    // not target that region's header, it is a side entry.
    //
    struct SideEntry
    {
        BasicBlock* m_pred;
        BasicBlock* m_startHeader;
        BasicBlock* m_target;
    };

    CompAllocator const   allocator = getAllocator(CMK_WasmCfgLowering);
    ArrayStack<SideEntry> sideEntries(allocator);

    for (BasicBlock* const block : Blocks())
    {
        if (!block->hasTryIndex())
        {
            continue;
        }

        // A handler nested inside a try carries the enclosing try's index, but for flow
        // purposes it is outside that try (see FlowGraphTryRegions::Build). Entering such
        // a block is not a try region side entry.
        //
        if (!BasicBlock::sameHndRegion(block, ehGetDsc(block->getTryIndex())->ebdTryBeg))
        {
            continue;
        }

        for (FlowEdge* const edge : block->PredEdges())
        {
            BasicBlock* const pred = edge->getSourceBlock();

            // Catchret edges do not represent real Wasm control flow; resumption
            // out of a catch is modelled by the post-try dispatch block.
            //
            if (pred->KindIs(BBJ_EHCATCHRET))
            {
                continue;
            }

            unsigned outermost = EHblkDsc::NO_ENCLOSING_INDEX;
            for (unsigned index = block->getTryIndex(); index != EHblkDsc::NO_ENCLOSING_INDEX;
                 index          = ehGetDsc(index)->ebdEnclosingTryIndex)
            {
                if (bbInTryRegions(index, pred))
                {
                    break;
                }

                outermost = index;
            }

            if (outermost == EHblkDsc::NO_ENCLOSING_INDEX)
            {
                // The source is already inside the innermost region, so this edge
                // does not cross any region boundary.
                //
                continue;
            }

            BasicBlock* const startHeader = ehGetDsc(outermost)->ebdTryBeg;

            if (startHeader == block)
            {
                // A normal entry, at the header of the outermost region entered.
                //
                continue;
            }

            JITDUMP("Side entry " FMT_BB " -> " FMT_BB ", entering try region headed by " FMT_BB "\n", pred->bbNum,
                    block->bbNum, startHeader->bbNum);

            sideEntries.Push({pred, startHeader, block});
        }
    }

    if (sideEntries.Empty())
    {
        JITDUMP("No try region side entries\n");
        return PhaseStatus::MODIFIED_NOTHING;
    }

    // Assign a dense index to each distinct side entry target, and record the chain of
    // try region headers the dispatch must traverse to reach it: innermost first,
    // ending at the header of the outermost region any side entry to it enters.
    //
    // A target can have several side entries entering at different depths; the longest
    // chain covers them all.
    //
    ArrayStack<BasicBlock*>                     targets(allocator);
    jitstd::vector<jitstd::vector<BasicBlock*>> targetPaths(allocator);
    WasmBlockToIndexMap                         giveIndex(allocator);

    for (SideEntry const& sideEntry : sideEntries.BottomUpOrder())
    {
        jitstd::vector<BasicBlock*> path(allocator);
        for (unsigned index = sideEntry.m_target->getTryIndex(); index != EHblkDsc::NO_ENCLOSING_INDEX;
             index          = ehGetDsc(index)->ebdEnclosingTryIndex)
        {
            BasicBlock* const header = ehGetDsc(index)->ebdTryBeg;
            path.push_back(header);

            if (header == sideEntry.m_startHeader)
            {
                break;
            }
        }

        assert(!path.empty());
        assert(path.back() == sideEntry.m_startHeader);

        unsigned index = 0;
        if (giveIndex.Lookup(sideEntry.m_target, &index))
        {
            // Both chains start at the target's own try region and walk outward through
            // the same enclosing region sequence, just stopping at different depths. So
            // the shorter must be a prefix of the longer, and keeping the longer covers
            // every side entry to this target.
            //
#ifdef DEBUG
            jitstd::vector<BasicBlock*> const& existing = targetPaths[index];
            size_t const                       common   = min(existing.size(), path.size());
            for (size_t p = 0; p < common; p++)
            {
                assert(existing[p] == path[p]);
            }
#endif

            if (path.size() > targetPaths[index].size())
            {
                targetPaths[index] = std::move(path);
            }
        }
        else
        {
            index = (unsigned)targets.Height();
            giveIndex.Set(sideEntry.m_target, index);
            targets.Push(sideEntry.m_target);
            targetPaths.push_back(std::move(path));
            JITDUMP("Side entry target %u is " FMT_BB "\n", index, sideEntry.m_target->bbNum);
        }
    }

    unsigned const numTargets = (unsigned)targets.Height();

    // Every region on some target's cascade chain needs a dispatcher.
    //
    ArrayStack<WasmTryEntryDispatch> dispatches(allocator);
    WasmBlockToIndexMap              giveDispatch(allocator);

    for (unsigned v = 0; v < numTargets; v++)
    {
        for (BasicBlock* const header : targetPaths[v])
        {
            unsigned dispatchIndex = 0;
            if (!giveDispatch.Lookup(header, &dispatchIndex))
            {
                giveDispatch.Set(header, (unsigned)dispatches.Height());
                dispatches.Push({header, nullptr, nullptr});
            }
        }
    }

    // Create the control variable and initialize it to a sentinel that lands in
    // every dispatcher's default case.
    //
    unsigned const controlVarNum      = lvaGrabTemp(/* shortLifetime */ false DEBUGARG("Wasm try entry dispatch"));
    lvaGetDesc(controlVarNum)->lvType = TYP_INT;

    // fgFirstBB cannot be a dispatch header.
    //
    assert(!fgFirstBB->hasTryIndex() && !fgFirstBB->hasHndIndex());

    {
        GenTree* const sentinel = gtNewIconNode((ssize_t)numTargets, TYP_INT);
        GenTree* const store    = gtNewStoreLclVarNode(controlVarNum, sentinel);
        LIR::Range     range    = LIR::SeqTree(this, store);
        LIR::AsRange(fgFirstBB).InsertAtBeginning(std::move(range));
    }

    // Create the dispatch blocks. This must happen before we wire up any switch
    // cases, since a case in one region may target the header of another.
    //
    for (WasmTryEntryDispatch& dispatch : dispatches.BottomUpOrder())
    {
        BasicBlock* const header = dispatch.m_header;

        // For a Wasm try/catch the header has already been split so that it holds
        // just the GT_WASM_JEXCEPT test, and normal entry continues on its false
        // edge. Otherwise split the header so the code it holds moves out of the way.
        //
        GenTree* const lastNode = header->GetLastLIRNode();

        if ((lastNode != nullptr) && lastNode->OperIs(GT_WASM_JEXCEPT))
        {
            dispatch.m_normalTarget = header->GetFalseTarget();
        }
        else
        {
            dispatch.m_normalTarget = fgSplitBlockAtBeginning(header);
        }

        dispatch.m_dispatcher = fgNewBBafter(BBJ_SWITCH, header, /* extendRegion */ false);
        dispatch.m_dispatcher->copyEHRegion(dispatch.m_normalTarget);
        dispatch.m_dispatcher->inheritWeight(header);

        fgReplaceJumpTarget(header, dispatch.m_normalTarget, dispatch.m_dispatcher);

        JITDUMP("Try region headed by " FMT_BB ": dispatcher " FMT_BB ", normal entry " FMT_BB "\n", header->bbNum,
                dispatch.m_dispatcher->bbNum, dispatch.m_normalTarget->bbNum);
    }

    // Wire up each dispatcher.
    //
    // For control var value v, a given dispatcher is only involved if its header is on
    // targets[v]'s cascade chain. At the innermost header's dispatcher control goes to
    // the target itself (or, when the target is this header, to the region's normal
    // entry) through a landing pad that restores the sentinel. Further out, control goes
    // to the next header inward; that header's dispatcher continues the cascade. Values
    // not on the chain, and the sentinel, use the default case.
    //
    for (WasmTryEntryDispatch const& dispatch : dispatches.BottomUpOrder())
    {
        BasicBlock* const header     = dispatch.m_header;
        BasicBlock* const dispatcher = dispatch.m_dispatcher;
        unsigned const    caseCount  = numTargets + 1;

        FlowEdge** const cases          = new (this, CMK_FlowEdge) FlowEdge*[caseCount];
        FlowEdge** const succs          = new (this, CMK_FlowEdge) FlowEdge*[caseCount];
        unsigned         numUniqueSuccs = 0;

        BlockToBlockMap    resetPads(allocator);
        BlockToFlowEdgeMap caseEdges(allocator);

        for (unsigned v = 0; v <= numTargets; v++)
        {
            BasicBlock* caseTarget = dispatch.m_normalTarget;

            if (v < numTargets)
            {
                jitstd::vector<BasicBlock*> const& path = targetPaths[v];

                size_t pos = path.size();
                for (size_t p = 0; p < path.size(); p++)
                {
                    if (path[p] == header)
                    {
                        pos = p;
                        break;
                    }
                }

                // This dispatcher must handle this case value
                //
                if (pos == 0)
                {
                    // This is the innermost dispatcher. Route flow through a per-target
                    // pad that resets the control var to a sentinel, so a subsequent
                    // normal entry to this region is not misdirected by a stale value.
                    //
                    BasicBlock* const dest =
                        (targets.BottomRef((int)v) == header) ? dispatch.m_normalTarget : targets.BottomRef((int)v);

                    if (!resetPads.Lookup(dest, &caseTarget))
                    {
                        BasicBlock* const pad = fgNewBBafter(BBJ_ALWAYS, dispatcher, /* extendRegion */ false);
                        pad->copyEHRegion(dest);
                        pad->inheritWeightPercentage(dispatcher, 0);

                        FlowEdge* const padEdge = fgAddRefPred(dest, pad);
                        padEdge->setLikelihood(1.0);
                        pad->SetTargetEdge(padEdge);

                        GenTree* const sentinel = gtNewIconNode((ssize_t)numTargets, TYP_INT);
                        GenTree* const store    = gtNewStoreLclVarNode(controlVarNum, sentinel);
                        LIR::Range     range    = LIR::SeqTree(this, store);
                        LIR::AsRange(pad).InsertAtEnd(std::move(range));

                        resetPads.Set(dest, pad);
                        caseTarget = pad;

                        JITDUMP("Reset pad " FMT_BB " for " FMT_BB "\n", pad->bbNum, dest->bbNum);
                    }
                }
                else if (pos < path.size())
                {
                    // Cascade inward. The next header always has a dispatcher, since
                    // dispatchers are created for every block on every chain.
                    //
                    caseTarget = path[pos - 1];
                    assert(giveDispatch.Lookup(caseTarget));
                }
            }

            FlowEdge* caseEdge = nullptr;
            if (caseEdges.Lookup(caseTarget, &caseEdge))
            {
                caseEdge->incrementDupCount();
                caseTarget->bbRefs++;
            }
            else
            {
                caseEdge = fgAddRefPred(caseTarget, dispatcher);
                caseEdge->setLikelihood(0.0);
                caseEdges.Set(caseTarget, caseEdge);
                succs[numUniqueSuccs++] = caseEdge;
            }

            cases[v] = caseEdge;
        }

        // The normal entry uses the default. Assume it carries all the profile weight
        // and that all side entries are cold. This must happen after the loop above,
        // since a case value this dispatcher does not route also falls to the normal
        // entry and so shares the default's edge.
        //
        cases[numTargets]->setLikelihood(1.0);

        BBswtDesc* const swtDesc = new (this, CMK_BasicBlock) BBswtDesc(succs, numUniqueSuccs, cases, caseCount, true);
        dispatcher->SetSwitch(swtDesc);

        GenTree* const controlVar = gtNewLclvNode(controlVarNum, TYP_INT);
        GenTree* const switchNode = gtNewOperNode(GT_SWITCH, TYP_VOID, controlVar);

        assert(dispatcher->isEmpty());
        LIR::Range range = LIR::SeqTree(this, switchNode);
        LIR::AsRange(dispatcher).InsertAtEnd(std::move(range));

        JITDUMP("Dispatcher " FMT_BB " for region headed by " FMT_BB ": %u cases, %u unique successors\n",
                dispatcher->bbNum, header->bbNum, caseCount, numUniqueSuccs);
    }

    fgHasSwitch = true;

    // Finally, redirect the side entry edges.
    //
    for (SideEntry const& sideEntry : sideEntries.BottomUpOrder())
    {
        BasicBlock* const pred = sideEntry.m_pred;

        unsigned   index = 0;
        bool const found = giveIndex.Lookup(sideEntry.m_target, &index);
        assert(found);

        // Sink the control var store into the pred when it has no other successor;
        // otherwise split the edge and put it there.
        //
        BasicBlock* transferBlock;
        if (pred->HasTarget() && (pred->GetTarget() == sideEntry.m_target) && !pred->isBBCallFinallyPairTail())
        {
            transferBlock = pred;
        }
        else
        {
            transferBlock = fgSplitEdge(pred, sideEntry.m_target);
        }

        GenTree* const targetIndex = gtNewIconNode((ssize_t)index, TYP_INT);
        GenTree* const store       = gtNewStoreLclVarNode(controlVarNum, targetIndex);
        LIR::Range     range       = LIR::SeqTree(this, store);

        if (transferBlock->isEmpty())
        {
            LIR::AsRange(transferBlock).InsertAtEnd(std::move(range));
        }
        else
        {
            LIR::InsertBeforeTerminator(transferBlock, std::move(range));
        }

        fgReplaceJumpTarget(transferBlock, sideEntry.m_target, targetPaths[index].back());

        JITDUMP("Side entry to " FMT_BB " (index %u) now enters via " FMT_BB " from " FMT_BB "\n",
                sideEntry.m_target->bbNum, index, targetPaths[index].back()->bbNum, transferBlock->bbNum);
    }

    // Weight moved from the side entry targets to the region headers, so any profile
    // data we had is no longer self-consistent.
    //
    if (fgPgoConsistent)
    {
        JITDUMP("Profile is now inconsistent: try region entry flow was rerouted\n");
        fgPgoConsistent = false;
    }

    fgInvalidateDfsTree();

    return PhaseStatus::MODIFIED_EVERYTHING;
}

//-----------------------------------------------------------------------------
// fgWasmTransformSccs: transform SCCs into reducible flow
//
// Returns:
//   suitable phase status
//
PhaseStatus Compiler::fgWasmTransformSccs()
{
    assert(fgNodeThreading == NodeThreading::LIR);

    FgWasm fgWasm(this);

    // hasBlocksOnlyReachableViaEH is intentionally unchecked here; multi-entry try
    // regions are now handled via the SCC transformation below instead of bailing out.
    //
    bool                    hasBlocksOnlyReachableViaEH = false;
    FlowGraphDfsTree* const dfsTree                     = fgWasm.WasmDfs(hasBlocksOnlyReachableViaEH);
    fgWasm.SetDfsAndTraits(dfsTree);

    // Build the try region descriptors.
    //
    FlowGraphTryRegions* tryRegions = FlowGraphTryRegions::Build(this, dfsTree);
    JITDUMPEXEC(FlowGraphTryRegions::Dump(tryRegions));

    // fgWasmRepairTryEntries just ran, so every region should be single entry.
    //
    if (tryRegions->HasSideEntry())
    {
        NYI_WASM("Try region side entry survived fgWasmRepairTryEntries");
    }

    FlowGraphNaturalLoops* const loops       = FlowGraphNaturalLoops::Find(dfsTree);
    bool                         transformed = false;

    // If there are irreducible loops, transform them.
    //
    if (loops->ImproperLoopHeaders() > 0)
    {
        JITDUMP("\nThere are irreducible loops.\n");

        ArrayStack<Scc*> sccs(getAllocator(CMK_WasmSccTransform));
        fgWasm.WasmFindSccs(sccs);
        assert(!sccs.Empty());

        transformed = fgWasm.WasmTransformSccs(sccs);
        assert(transformed);

#ifdef DEBUG
        // Rebuild DFS and loops; verify no improper headers remain.
        // We should not have altered the EH reachability of any block.
        //
        bool              hasBlocksOnlyReachableViaEH2 = false;
        FlowGraphDfsTree* dfsTree2                     = fgWasm.WasmDfs(hasBlocksOnlyReachableViaEH2);
        assert(!hasBlocksOnlyReachableViaEH2);
        FlowGraphNaturalLoops* loops2 = FlowGraphNaturalLoops::Find(dfsTree2);
        assert(loops2->ImproperLoopHeaders() == 0);
#endif
    }

    return transformed ? PhaseStatus::MODIFIED_EVERYTHING : PhaseStatus::MODIFIED_NOTHING;
}

//------------------------------------------------------------------------
// fgWasmControlFlow: determine how to emit control flow instructions for wasm
//
// Notes:
//
// Wasm Control Flow: naive algorithm (no if/else)
//
// * We consider only normal flow here, so eg callfinally just proceeds to the callfinally ret
// * Funclets have been identified and separated (though this is not strictly required). With
//   suitable RPO we can model funclet flow disjointly from main method flow
// * A prior pass has removed all irreducible flow.
//
// First we build a (normal flow) loop aware RPO.
//
// Each loop creates a Wasm LOOP/END. Since all loops are reducible and the body is compact the entry
// is the first lexical block and the extent is the lexically last block. The only back-edges are loop back edges.
//
// Each non-contiguous forward branch potentially creates a block. The only trick is figuring out how to
// arrange the block begins so we have proper nesting of Wasm blocks and Wasm loops.
//
// Since we have linear order of basic blocks, each non-contiguous forward branch can be characterized
// by the source and destination basic block indices in the order. Eg [0, 4]. So an interval begins at
// the start of the first block and ends at the start of the second.
//
// Each basic block start may be the end of some loops and /or a block. Or both. Note multiple
// blocks that end at the same point are not necessary.
//
// We walk the LaRPO from front to back.
// * If we see a loop head, we record a loop interval [x,y]. This extent cannot be altered.
// * If we see a noncontiguous branch (or switch), we record a block interval [a,b]. Here
//   b must remain fixed but we can increase a as needed to accomplish nesting.
//   For switches we will create multiple [a,b0], [a, b1]...
//
// If a forward branch targets a block that already has an interval ending at that block, we do
// not need a new interval for the branch. Because we're walking front to back, we will have already
// recorded an interval that starts earlier.
//
// We then scan the intervals in non-decreasing start order, looking for earlier intervals that contain
// the start of the current interval but not the end. When we find one, the start of the current interval
// will need to decrease so the earlier interval can nest inside. That is, if we have a:[0, 4] and b:[2,6] we
// will need to decrease the start of b to match a and then reorder, and emit them as b:[0,6], a[0,4].
//
// To save some time we also create a union-find like setup to identify the first interval in a set of
// conflicting intervals. Say we have a:[0,4] b:[2,6] c:[5,7]. When we see that b conflicts with a,
// we note 'a' as the conflict "chain" for b, and also track the conflict extent in a. Then when
// we scan intervals for c, we see it conflicts with the chain starting at a, and we add it to the chain.
// The net result is a:[0,4(7)], b:[2,6]-->a, c:[5,7]-->a.
//
// Then we order on their conflict chain start and end extent, and so would emit c:[0,7], b:[0,6], a:[0,4]
//
// We then can use the properly ordered and nested intervals to track the control stack depth as we
// traverse the blocks in loop-aware RPO order, and emit the proper Wasm control flow.
//
// In what follows we co-opt the bbPreorderNum slot of each block to instead hold the index of the
// block in the loop-aware RPO.
//
// Return Value:
//    PhaseStatus indicating whether the flow graph was modified.
//
// Still TODO
// * tail calls (RETURN_CALL)
// * Rethink need for BB0 (have m_end refer to end of last block in range, not start of first block after)
//
PhaseStatus Compiler::fgWasmControlFlow()
{
    assert(fgNodeThreading == NodeThreading::LIR);

    // -----------------------------------------------
    // (1) Build loop-aware RPO layout
    //
    // We don't install our DFS tree as "the" DFS tree as it is non-standard.
    //
    FgWasm                  fgWasm(this);
    bool                    hasBlocksOnlyReachableViaEH = false;
    FlowGraphDfsTree* const dfsTree                     = fgWasm.WasmDfs(hasBlocksOnlyReachableViaEH);

    if (hasBlocksOnlyReachableViaEH)
    {
        // We should not get here now that we are running fgWasmEHFlow upstream.
        //
        JITDUMP("\nThere are blocks only reachable via EH\n");
        NYI_WASM("Method has blocks only reachable via EH");
        return PhaseStatus::MODIFIED_NOTHING;
    }

    assert(dfsTree->IsForWasm());

    // Layout below only covers blocks the DFS reaches; any other block would be
    // emitted out of place and can produce an invalid function body.
    //
    if (dfsTree->GetPostOrderCount() != fgBBcount)
    {
        JITDUMP("\nWasm DFS reached %u of %u blocks\n", dfsTree->GetPostOrderCount(), fgBBcount);
        NYI_WASM("Method has blocks not reachable from any wasm function entry");
        return PhaseStatus::MODIFIED_NOTHING;
    }

    FlowGraphNaturalLoops* const loops = FlowGraphNaturalLoops::Find(dfsTree);

    // We should have transformed these away earlier
    //
    assert(loops->ImproperLoopHeaders() == 0);

    // Create descriptions of the try regions that can be enumerated in RPO
    //
    FlowGraphTryRegions* const tryRegions = FlowGraphTryRegions::Build(this, dfsTree);
    JITDUMPEXEC(FlowGraphTryRegions::Dump(tryRegions));

    // A wasm try region is a lexically nested construct, so it can only be entered at
    // its header. Nothing between fgWasmRepairTryEntries and here should introduce a
    // side entry, but if one appears we cannot express the region.
    //
    if (tryRegions->HasSideEntry())
    {
        NYI_WASM("Try region side entry");
    }

    // Our interval ends are at the starts of blocks, so we need a block that
    // comes after all existing blocks. So allocate one extra slot.
    //
    const unsigned dfsCount = dfsTree->GetPostOrderCount();
    JITDUMP("\nCreating try-aware / loop-aware RPO (%u blocks)\n", dfsCount);

    BasicBlock** const initialLayout = new (this, CMK_WasmCfgLowering) BasicBlock*[dfsCount + 1];

    // Note this DFS includes funclets, they should each be contiguous and appear after
    // the main method in the order.
    //
    unsigned numBlocks     = 0;
    auto     addToSequence = [initialLayout, &numBlocks](BasicBlock* block) {
        JITDUMP("%03u " FMT_BB "\n", numBlocks, block->bbNum);
        // Set the block's ordinal.
        block->bbPreorderNum       = numBlocks;
        initialLayout[numBlocks++] = block;
    };

    fgVisitBlocksInTryAwareLoopAwareRPO(dfsTree, tryRegions, loops, addToSequence);
    assert(numBlocks == dfsCount);

    // Splice in a fake BB0. Heap-allocated because it is published
    // in fgIndexToBlockMap and accessed during codegen.
    //
    BasicBlock* bb0 = new (this, CMK_WasmCfgLowering) BasicBlock();
    INDEBUG(bb0->bbNum = 0;);
    bb0->SetFlagsRaw(BBF_EMPTY);
    bb0->bbPreorderNum       = numBlocks;
    bb0->bbPostorderNum      = dfsTree->GetPostOrderCount();
    initialLayout[numBlocks] = bb0;

    // -----------------------------------------------
    // (2) Build the intervals
    //
    // Allocate interval and scratch vectors. We'll use the scratch vector to keep track of
    // block intervals that end at a certain point.
    //
    fgWasmIntervals = new (this, CMK_WasmCfgLowering) jitstd::vector<WasmInterval*>(getAllocator(CMK_WasmCfgLowering));
    jitstd::vector<WasmInterval*> scratch(numBlocks, nullptr, getAllocator(CMK_WasmCfgLowering));

    for (unsigned int cursor = 0; cursor < numBlocks; cursor++)
    {
        BasicBlock* const block = initialLayout[cursor];

        // See if we entered any loops or trys.
        //
        FlowGraphNaturalLoop* const loop      = loops->GetLoopByHeader(block);
        FlowGraphTryRegion* const   tryRegion = tryRegions->GetTryRegionByHeader(block);

        // If we have both, the loop is logically "outside" the try, so we build its interval first.
        //
        if (loop != nullptr)
        {
            unsigned endCursor = 0;

            if (tryRegions->NumTryCatchRegions() == 0)
            {
                // Loop bodies are contiguous in the LaRPO, so the end position
                // is the header position plus the number of blocks in the loop.
                //
                endCursor = cursor + loop->NumLoopBlocks();

#ifdef DEBUG
                unsigned endCursorCheck = cursor;
                while ((endCursorCheck < numBlocks) && loop->ContainsBlock(initialLayout[endCursorCheck]))
                {
                    endCursorCheck++;
                }
                assert(endCursor == endCursorCheck);
#endif
            }
            else
            {
                // We may have increased the loop extent (moved the end) to accommodate try regions
                // that begin in the loop but can end outside. Find the last such block...
                //
                AddCodeDscMap* const acdMap = fgGetAddCodeDscMap();

                loop->VisitLoopBlocksPostOrder([&, this](BasicBlock* block) {
                    endCursor = max(endCursor, block->bbPreorderNum + 1);

                    // If this loop block is the header of a try region that requires runtime
                    // resumption, also account for the throw-helper blocks of that try region.
                    // Those blocks form the try interval's end-block (per VisitWasmSuccs they
                    // are sequenced after the region's true successors), and the try interval
                    // must perfectly nest inside this loop interval.
                    //
                    FlowGraphTryRegion* const innerTry = tryRegions->GetTryRegionByHeader(block);
                    if ((acdMap != nullptr) && (innerTry != nullptr) && innerTry->RequiresRuntimeResumption())
                    {
                        AcdKeyDesignator dsg;
                        const unsigned   blockData = bbThrowIndex(block, &dsg);
                        for (const AddCodeDscKey& key : AddCodeDscMap::KeyIteration(acdMap))
                        {
                            if (key.Data() != blockData)
                            {
                                continue;
                            }

                            AddCodeDsc* acd = nullptr;
                            acdMap->Lookup(key, &acd);

                            if (acd->acdUsed && (acd->acdDstBlk != nullptr))
                            {
                                endCursor = max(endCursor, acd->acdDstBlk->bbPreorderNum + 1);
                            }
                        }
                    }
                    return BasicBlockVisit::Continue;
                });

                assert(endCursor >= (cursor + loop->NumLoopBlocks()));

                if (endCursor > (cursor + loop->NumLoopBlocks()))
                {
                    JITDUMP("Loop " FMT_LP " end extent extended by %u blocks to accommodate partially enclosed trys\n",
                            loop->GetIndex(), endCursor - (cursor + loop->NumLoopBlocks()));
                }
            }

            assert(endCursor > 0);
            assert(endCursor <= numBlocks);

            WasmInterval* const loopInterval = WasmInterval::NewLoop(this, block, initialLayout[endCursor]);

            // We assume here that a block is only the header of one loop.
            //
            fgWasmIntervals->push_back(loopInterval);
        }

        if ((tryRegion != nullptr) && tryRegion->RequiresRuntimeResumption())
        {
            // This interval will inspire a try_table in codegen to handle the resumption
            // request from the runtime.
            //
            unsigned const      tryEndCursor = cursor + tryRegion->NumBlocks();
            WasmInterval* const tryInterval  = WasmInterval::NewTry(this, block, initialLayout[tryEndCursor]);
            fgWasmIntervals->push_back(tryInterval);

            // Pair the TRY with an [exnref]-wrapper Block whose end lands at the
            // BBF_CATCH_RESUMPTION dispatcher so catch_ref resumes there.
            //
            assert(block->KindIs(BBJ_COND));
            BasicBlock* const cresume = block->GetTrueTarget();
            assert((cresume != nullptr) && cresume->HasFlag(BBF_CATCH_RESUMPTION));
            unsigned const      wrapperEndCursor = max(tryEndCursor, cresume->bbPreorderNum);
            WasmInterval* const wrapperInterval =
                WasmInterval::NewExnRefWrapper(this, block, initialLayout[wrapperEndCursor]);
            fgWasmIntervals->push_back(wrapperInterval);
        }

        // Now see where block branches to...
        //
        WasmSuccessorEnumerator successors(this, block, /* useProfile */ true);
        for (BasicBlock* const succ : successors)
        {
            unsigned const succNum = succ->bbPreorderNum;

            // We ignore back edges; they don't inspire blocks.
            //
            if (succNum <= cursor)
            {
                JITDUMP("Backedge " FMT_BB "[%u] -> " FMT_BB "[%u]\n", block->bbNum, cursor, succ->bbNum, succNum);

                // The backedge target should be a loop header.
                // (TODO: scan loop stack to verify the loop is on the stack?)
                //
                // Note we currently bail out way above if there are any irreducible loops.
                //
                assert(loops->GetLoopByHeader(succ) != nullptr);
                continue;
            }

            // A branch out of a wasm try/catch needs an explicit Block target
            // even when the succ is contiguous or cold.
            //
            EHblkDsc* const blockTryDsc            = ehGetBlockTryDsc(block);
            bool const      isCrossingTryCatchExit = (blockTryDsc != nullptr) && blockTryDsc->HasCatchHandler() &&
                                                !bbInTryRegions(ehGetIndex(blockTryDsc), succ);

            // Branch to next needs no block, unless this is a switch or next is a throw helper.
            // We may need to branch to a throw helper mid-block, so can't always fall through.
            //
            if ((succNum == (cursor + 1)) && !block->KindIs(BBJ_SWITCH) && !(succ->HasFlag(BBF_THROW_HELPER)) &&
                !isCrossingTryCatchExit)
            {
                continue;
            }

            // Branch to cold block needs no block (presumably something EH related).
            // Eventually we need to case these out and handle them better.
            //
            if ((succNum >= numBlocks) && !isCrossingTryCatchExit)
            {
                continue;
            }

            // See if we already have a block that ends at this point and starts before.
            //
            WasmInterval* const existingBlock = scratch[succNum];

            if (existingBlock != nullptr)
            {
                // If so we don't need to track this branch.
                //
                JITDUMP("Subsumed " FMT_BB "[%u] -> " FMT_BB "[%u]\n", block->bbNum, cursor, succ->bbNum, succNum);
                assert(existingBlock->Start() <= cursor);
                continue;
            }

            // Non-contiguous, non-subsumed forward branch. If it exits enclosing
            // try/catch regions, start the Block at the outermost escaped catch-try
            // so the Block encloses those trys' ends. Each Try emits a trailing
            // validation `unreachable` after its `end`; starting only at the innermost
            // try would nest the Block inside an outer try sharing this target as its
            // end cursor, so the branch would land on that `unreachable` instead of the
            // continuation. Single-level try/catch is unchanged (outermost == innermost).
            //
            BasicBlock* blockStart = block;
            for (EHblkDsc* tryDsc = ehGetBlockTryDsc(block); tryDsc != nullptr;)
            {
                // Once succ is contained in an enclosing try, all outer trys contain it
                // too, so the branch does not exit them.
                //
                if (bbInTryRegions(ehGetIndex(tryDsc), succ))
                {
                    break;
                }

                if (tryDsc->HasCatchHandler())
                {
                    blockStart = tryDsc->ebdTryBeg;
                }

                tryDsc = (tryDsc->ebdEnclosingTryIndex == EHblkDsc::NO_ENCLOSING_INDEX)
                             ? nullptr
                             : ehGetDsc(tryDsc->ebdEnclosingTryIndex);
            }

            WasmInterval* const branch = WasmInterval::NewBlock(this, blockStart, initialLayout[succNum]);
            fgWasmIntervals->push_back(branch);

            // Remember an interval end here
            //
            scratch[succNum] = branch;

            JITDUMP("Adding block interval for " FMT_BB "[%u] -> " FMT_BB "[%u]\n", blockStart->bbNum,
                    blockStart->bbPreorderNum, succ->bbNum, succNum);
        }
    }

#ifdef DEBUG
    if (verbose)
    {
        // Display the raw intervals...
        //
        JITDUMP("\n-------------- Initial set of wasm intervals\n");
        for (WasmInterval* interval : *fgWasmIntervals)
        {
            JITDUMPEXEC(interval->Dump());
        }
        JITDUMP("--------------\n\n");
    }

    // Verify that try intervals perfectly nest with respect to loop intervals
    // (either disjoint or one fully contains the other). If a try overlapped a
    // loop, later conflict resolution would widen the try's start back past the
    // loop header, leaving codegen unable to find GT_WASM_JEXCEPT at the try's
    // start block.
    //
    for (WasmInterval* const tryI : *fgWasmIntervals)
    {
        if (!tryI->IsTry())
        {
            continue;
        }

        for (WasmInterval* const loopI : *fgWasmIntervals)
        {
            if (!loopI->IsLoop())
            {
                continue;
            }

            const unsigned ts = tryI->Start();
            const unsigned te = tryI->End();
            const unsigned ls = loopI->Start();
            const unsigned le = loopI->End();

            const bool disjoint     = (te <= ls) || (le <= ts);
            const bool loopContains = (ls <= ts) && (te <= le);
            const bool tryContains  = (ts <= ls) && (le <= te);

            if (!(disjoint || loopContains || tryContains))
            {
                JITDUMP("Try interval ");
                JITDUMPEXEC(tryI->Dump());
                JITDUMP(" overlaps loop interval ");
                JITDUMPEXEC(loopI->Dump());
                assert(!"Try and loop intervals must perfectly nest");
            }
        }
    }

    // Verify that an adjacent forward edge that cannot fall through, because a Try or
    // ExnRefWrapper interval ends at its target (see BasicBlock::CanRemoveJumpToTarget),
    // has a plain Block interval enclosing the source and ending at the target, so the
    // explicit branch codegen emits has a label to bind to. For example, a callfinally
    // whose continuation follows the end of a try_table:
    //
    //   block                ;; Block interval ending at the continuation
    //     try_table ...
    //       ...
    //       call_indirect    ;; call the finally
    //       br 1             ;; branch to the continuation
    //     end                ;; end of try_table
    //     unreachable        ;; fall-through from the try_table would trap here
    //   end
    //   ...                  ;; continuation
    //
    for (unsigned cursor = 0; cursor < numBlocks; cursor++)
    {
        BasicBlock* const block = initialLayout[cursor];
        BasicBlock* const next  = initialLayout[cursor + 1];

        bool const fallsToNext = (block->KindIs(BBJ_ALWAYS, BBJ_CALLFINALLYRET) && block->TargetIs(next)) ||
                                 (block->KindIs(BBJ_COND) && block->FalseTargetIs(next));
        if (!fallsToNext)
        {
            continue;
        }

        bool endsTryOrWrapper = false;
        bool hasBlockTarget   = false;
        for (WasmInterval* const interval : *fgWasmIntervals)
        {
            if (interval->End() != (cursor + 1))
            {
                continue;
            }

            if (interval->IsTry() || interval->IsExnRefWrapper())
            {
                endsTryOrWrapper = true;
            }
            else if (!interval->IsLoop() && (interval->Start() <= cursor))
            {
                hasBlockTarget = true;
            }
        }

        if (endsTryOrWrapper && !hasBlockTarget)
        {
            JITDUMP(FMT_BB "[%u] -> " FMT_BB "[%u] crosses a Try/ExnRefWrapper end without a Block target\n",
                    block->bbNum, cursor, next->bbNum, cursor + 1);
            assert(!"Wasm fall-through across a Try/ExnRefWrapper end needs a Block target");
        }
    }
#endif

    // -----------------------------------------------
    // (3) Find intervals that overlap
    //
    // See if this interval conflicts with any other. If so,
    // add the interval to that intervals conflict set, and return
    // the conflict set for further resolution.
    //
    // Since this is only looking at prior intervals it could be
    // merged with (2) above.
    //

    // Cross-try-exit Block intervals are backdated to start at the try
    // header; sort by Start so resolve sees intervals in non-decreasing
    // start order.
    //
    jitstd::sort(fgWasmIntervals->begin(), fgWasmIntervals->end(), [](WasmInterval* i1, WasmInterval* i2) {
        return i1->Start() < i2->Start();
    });

    auto resolve = [this](WasmInterval* const current) {
        for (WasmInterval* prior : *fgWasmIntervals)
        {
            // We only need to consider intervals that start at the same point or earlier.
            //
            if (prior == current)
            {
                break;
            }

            // We should be walking in non-decreasing start order
            //
            assert(prior->Start() <= current->Start());

            // We may have chained this previous interval to another even earlier.
            // Find the head of that chain.
            //
            WasmInterval* const priorChain = prior->FetchAndUpdateChain();
            assert(priorChain->Start() <= current->Start());

            // See if the current interval starts at or inside
            // the chain interval and ends outside.
            //
            if ((current->Start() < priorChain->ChainEnd()) && (current->End() > priorChain->ChainEnd()))
            {
                current->SetChain(priorChain);
                break;
            }

            // See if the current interval starts at or inside
            // the prior interval and ends outside.
            //
            if ((current->Start() < prior->End()) && (current->End() > prior->End()))
            {
                // Note we chain to the chain interval, not the prior interval
                //
                // Say we have [0,3] [1,4] [2,6] [3,5].
                //
                // Examining [1,4], we see a conflict with [0,3], and so we chain [1,4] to [0,3].
                //  (and the "chain end of [0,3] is now [0,4])
                // Examining [2,6], we see a conflict with [0,3], and so we chain [2,6] to [0,3].
                //  (and the "chain end of [0,3] is now [0,6])
                //
                // When examining [3,5] we don't see a conflict with [0,6] or [0,3].
                // But there is a conflict with [1,4], which is chained to [0,3]
                // so we chain [3,5] to [0,3] instead of to [1,4].
                //
                // And after sorting we then emit [0,6] [0,5] [0,4] [0,3]
                //
                current->SetChain(priorChain);
                break;
            }
        }
    };

    for (WasmInterval* interval : *fgWasmIntervals)
    {
        resolve(interval);
    }

#ifdef DEBUG
    if (verbose)
    {
        JITDUMP("\n-------------- After finding conflicts\n");
        for (WasmInterval* iv : *fgWasmIntervals)
        {
            JITDUMPEXEC(iv->Dump());
        }
        JITDUMP("--------------\n\n");
    }
#endif

    // (4) Sort to put intervals in proper nesting order
    //
    // Sort by chain start index (ascending) then actual end index (descending) then isLoop
    //
    auto comesBefore = [](WasmInterval* i1, WasmInterval* i2) {
        WasmInterval* const chain1 = i1->Chain();
        WasmInterval* const chain2 = i2->Chain();

        // Lowest chain start
        //
        if (chain1->Start() < chain2->Start())
        {
            return true;
        }

        if (chain2->Start() < chain1->Start())
        {
            return false;
        }

        // Highest end
        //
        if (i1->End() > i2->End())
        {
            return true;
        }

        if (i2->End() > i1->End())
        {
            return false;
        }

        // Tiebreakers for exactly overlapping cases:
        // loops before blocks, blocks before trys
        //
        // One or both is a loop
        //
        if (i1->IsLoop() != i2->IsLoop())
        {
            return i1->IsLoop();
        }

        if (i1->IsLoop() && i2->IsLoop())
        {
            return false;
        }

        // Neither is a loop
        //
        if (i1->IsBlock() != i2->IsBlock())
        {
            return i1->IsBlock();
        }

        // Order regular blocks before ExnRef-wrapper blocks so the wrapper
        // sits immediately outside its paired TRY (depth 0 from catch_ref).
        //
        if (i1->IsBlock())
        {
            if (i1->IsExnRefWrapper() != i2->IsExnRefWrapper())
            {
                return i2->IsExnRefWrapper();
            }
        }

        // Either both are (regular or wrapper) blocks, or both are trys.
        //
        return false;
    };

    jitstd::sort(fgWasmIntervals->begin(), fgWasmIntervals->end(), comesBefore);

#ifdef DEBUG
    if (verbose)
    {
        JITDUMP("\n-------------- After sorting\n");
        for (WasmInterval* interval : *fgWasmIntervals)
        {
            JITDUMPEXEC(interval->Dump());
        }
        JITDUMP("--------------\n\n");
    }
#endif

    // (5) Reorder the blocks
    //
    // Todo: verify this ordering is compatible with our EH story.
    //
    // If we use an explicit EH state marker, likely we do not need
    // to keep the try region contiguous.
    //
    // If we need contiguous trys we can likely create a try-aware
    // loop-aware RPO, since both regions will be single-entry.
    // The main trick is to figure out both the extent of the try region
    // and if there is a block that is both try entry and loop header,
    // which is nested in which.
    //
    JITDUMP("Reordering block list\n");
    BasicBlock* lastBlock = nullptr;

    for (unsigned int cursor = 0; cursor < numBlocks; cursor++)
    {
        BasicBlock* const block = initialLayout[cursor];

        if (cursor == 0)
        {
            assert(block == fgFirstBB);
            lastBlock = block;
        }
        else
        {
            fgUnlinkBlock(block);
            fgInsertBBafter(lastBlock, block);

            // If the last block was the end of a handler, we may need
            // to update the enclosing region endpoint.
            //
            // Because we are not keeping try regions contiguous,
            // we can't and don't need to do the same for a try.
            //
            if (ehIsBlockHndLast(lastBlock) && block->hasHndIndex() && BasicBlock::sameHndRegion(lastBlock, block))
            {
                fgSetHndEnd(ehGetBlockHndDsc(block), block);
            }
            lastBlock = block;
        }

        // If BBJ_COND true target is branch to next,
        // reverse the condition
        //
        if (block->KindIs(BBJ_COND))
        {
            const unsigned trueNum  = block->GetTrueTarget()->bbPreorderNum;
            const unsigned falseNum = block->GetFalseTarget()->bbPreorderNum;

            if (trueNum == falseNum)
            {
                // If branch is degenerate update to BBJ_ALWAYS
                fgRemoveConditionalJump(block);
            }
            else
            {
                // If the true target is the next block, reverse the branch
                //
                const bool reverseCondition = trueNum == (cursor + 1);

                if (reverseCondition)
                {
                    JITDUMP("Reversing condition in " FMT_BB " to allow fall through to " FMT_BB "\n", block->bbNum,
                            block->GetTrueTarget()->bbNum);

                    GenTree* const test = block->GetLastLIRNode();
                    assert(test->OperIs(GT_JTRUE));
                    {
                        GenTree* const cond = gtReverseCond(test->AsOp()->gtOp1);
                        // Ensure `gtReverseCond` did not create a new node.
                        assert(cond == test->AsOp()->gtOp1);
                        test->AsOp()->gtOp1 = cond;
                    }

                    // Rewire the flow
                    //
                    std::swap(block->TrueEdgeRef(), block->FalseEdgeRef());
                }
                else
                {
                    JITDUMP("NOT Reversing condition in " FMT_BB "\n", block->bbNum);
                }
            }
        }
    }

    // (6) Opportunistically express some Block intervals as if or if/else.
    //
    // A Block opened at a BBJ_COND that branches to the Block's end and falls
    // into the next block can instead be an `if` opened by the branch (with the
    // condition reversed):
    //
    //   block                  cond'
    //     cond                 if
    //     br_if 0         =>     A
    //     A                    end
    //   end
    //
    // If additionally the enclosing Block opened at the same point ends just
    // after the else part, the then part ends by branching there, and the
    // else part is only reached from the BBJ_COND, both Blocks become a single
    // if/else:
    //
    //   block                  cond'
    //     block                if
    //       cond                 A
    //       br_if 0         =>   (br elided)
    //       A                  else
    //       br 1                 B
    //     end                  end
    //     B
    //   end
    //
    {
        unsigned wasmCursor = 0;
        unsigned numIfs     = 0;

        for (unsigned cursor = 0; cursor < numBlocks; cursor++)
        {
            // Find the intervals that codegen opens at this block.
            //
            unsigned const firstOpened = wasmCursor;
            while ((wasmCursor < fgWasmIntervals->size()) &&
                   (fgWasmIntervals->at(wasmCursor)->Chain()->Start() <= cursor))
            {
                wasmCursor++;
            }

            unsigned const numOpened = wasmCursor - firstOpened;
            if (numOpened == 0)
            {
                continue;
            }

            BasicBlock* const block = initialLayout[cursor];
            BasicBlock* const next  = initialLayout[cursor + 1];

            if (!block->KindIs(BBJ_COND) || !block->FalseTargetIs(next) || !block->CanRemoveJumpToTarget(next, this))
            {
                continue;
            }

            GenTree* const jtrue = block->GetLastLIRNode();
            if ((jtrue == nullptr) || !jtrue->OperIs(GT_JTRUE) || !jtrue->gtGetOp1()->OperIsCompare())
            {
                continue;
            }

            unsigned const trueNum = block->GetTrueTarget()->bbPreorderNum;
            if ((trueNum <= (cursor + 1)) || (trueNum >= numBlocks))
            {
                continue;
            }

            // The `if` is opened by the branch, after the block's other code, so
            // that code must not branch to the `if` end (eg a throw helper).
            //
            BasicBlock* const trueTarget = initialLayout[trueNum];
            if (trueTarget->HasFlag(BBF_THROW_HELPER))
            {
                continue;
            }

            // The innermost interval opened here must be the Block for the branch.
            //
            WasmInterval* const inner = fgWasmIntervals->at(wasmCursor - 1);
            if (!inner->IsBlock() || inner->IsExnRefWrapper() || (inner->Start() != cursor) ||
                (inner->End() != trueNum))
            {
                continue;
            }

            bool isIfElse = false;

            if (numOpened >= 2)
            {
                WasmInterval* const outer = fgWasmIntervals->at(wasmCursor - 2);

                if (outer->IsBlock() && !outer->IsExnRefWrapper() && (outer->End() < numBlocks))
                {
                    BasicBlock* const thenLast = initialLayout[trueNum - 1];
                    BasicBlock* const join     = initialLayout[outer->End()];

                    if (thenLast->KindIs(BBJ_ALWAYS) && thenLast->TargetIs(join) &&
                        (trueTarget->GetUniquePred(this) == block) && !join->HasFlag(BBF_THROW_HELPER) &&
                        !bbIsHandlerBeg(trueTarget))
                    {
                        JITDUMP("Block intervals [%u,%u] and [%u,%u] become if/else at " FMT_BB "\n", outer->Start(),
                                outer->End(), inner->Start(), inner->End(), block->bbNum);
                        outer->SetIfElse(trueNum);
                        inner->SetIfInner();
                        isIfElse = true;
                    }
                }
            }

            if (!isIfElse)
            {
                JITDUMP("Block interval [%u,%u] becomes if at " FMT_BB "\n", inner->Start(), inner->End(),
                        block->bbNum);
                inner->SetIf();
            }

            // The `if` runs the then part (the next block) when the original
            // condition is false, so reverse the condition and swap the targets.
            //
            GenTree* const cond = gtReverseCond(jtrue->gtGetOp1());
            assert(cond == jtrue->gtGetOp1());
            std::swap(block->TrueEdgeRef(), block->FalseEdgeRef());
            numIfs++;
        }

        JITDUMP("Formed %u wasm if%s\n", numIfs, (numIfs == 1) ? "" : "s");
    }

    // Publish the index to block map for use during codegen.
    //
    fgIndexToBlockMap = initialLayout;

    // Verify the physical block order (what codegen walks) agrees with the assigned
    // preorder numbers (what the wasm intervals / codegen cursor are keyed on).
    //
#ifdef DEBUG
    {
        unsigned order = 0;
        for (BasicBlock* const block : Blocks())
        {
            if (block->bbPreorderNum != order)
            {
                JITDUMP("Blocks out of order: " FMT_BB " has order %u, but bbPreorderNum=%u\n", block->bbNum, order,
                        block->bbPreorderNum);
            }
            assert((block->bbPreorderNum == order) && "block order disagrees with preorder num");
            order++;
        }
    }

    {
        // Verify that each funclet's blocks are contiguous.
        //
        jitstd::vector<bool> regionClosed(compFuncInfoCount, false, getAllocator(CMK_DebugOnly));
        unsigned             prevRegion = UINT_MAX;
        for (BasicBlock* const block : Blocks())
        {
            const unsigned region = bbFuncletRegionOf(block);
            assert(region < compFuncInfoCount);

            if (region != prevRegion)
            {
                if (prevRegion != UINT_MAX)
                {
                    regionClosed[prevRegion] = true;
                }

                if (regionClosed[region])
                {
                    JITDUMP("Wasm function region %u is not contiguous: " FMT_BB " re-enters it\n", region,
                            block->bbNum);
                }
                assert(!regionClosed[region] &&
                       "wasm function region (main method / funclet) blocks are not contiguous");

                prevRegion = region;
            }
        }
    }
#endif // DEBUG

    JITDUMPEXEC(fgDumpWasmControlFlow());
    JITDUMPEXEC(fgDumpWasmControlFlowDot());

    // By publishing the index to block map, we are also indicating
    // that try regions may no longer be contiguous.
    //
    assert(!fgTrysContiguous());

    return PhaseStatus::MODIFIED_EVERYTHING;
}

inline bool treeIsNonExceptGCSafePoint(GenTree* tree, Compiler* comp)
{
    if (tree->IsCall())
    {
        // All non-helper calls are considered safe points. A helper is a GC safepoint if it is not marked as NoGC.
        return !tree->IsHelperCall() || !comp->s_helperCallProperties.IsNoGC(tree->AsCall()->GetHelperNum());
    }

    return tree->OperIs(GT_GCPOLL);
}

//------------------------------------------------------------------------
// fgWasmFindGCRefCandidates: Identify GC ref locals which are candidates to live in Wasm locals by determining if they
// are GC-safe (unexposed to GC).
//
// Notes:
//    This is a dataflow analysis which uses existing liveness information to identify JIT locals which may be placed in
//    Wasm locals at regalloc time. We limit these to locals which do not require a gc-visible home. For Wasm, a
//    gc-visible home is on the shadow stack. We mark a gc-ref local as a candidate for a Wasm local if the analysis
//    determines there is no liveness across a GC safepoint for the local definition itself. A GC safepoint is an
//    operation whose codegen instructions may trigger a GC. We split safepoints into exceptional and non-exceptional
//    safepoints. Non exceptional safepoints are:
//      - Any explicit GC_POLL
//      - All calls, except helpers marked as NO_GC
//      - Invocations of a finally funclet (the only safepoint not explicitly expressed as an LIR node)
//    Exceptional safepoints are:
//       - Any node NOT otherwise in the first category which may throw. In these cases the only possible GC collecting
//       path is the throwing path.
//         Exceptional safepoint nodes are treated differently, because locals live into them are only meaningfully
//         exposed to GC if they are also live into a reachable handler block.
//    IMPORTANT: A tree temporary that is the result of a LCL_VAR may still be live across a safepoint even if the local
//    is dead at that safepoint from a liveness perspective. fgWasmSpillRefs handles these cases by checking the list of
//    candidates generated from this pass and giving a temporary a gc-visible home if necessary.
PhaseStatus Compiler::fgWasmFindGCRefCandidates()
{
#define DISP_SAFEPOINT(msg, block, tree, liveInto)                                                                     \
    do                                                                                                                 \
    {                                                                                                                  \
        JITDUMP((msg), (block)->bbNum);                                                                                \
        DISPNODE((tree));                                                                                              \
        JITDUMP("Live across: ");                                                                                      \
        JITDUMPEXEC(dumpConvertedVarSet(this, (liveInto)));                                                            \
        JITDUMP("\n");                                                                                                 \
    } while (0)

    if (lvaTrackedCount == 0)
    {
        return PhaseStatus::MODIFIED_NOTHING;
    }

    VARSET_TP              liveAcrossGC = VarSetOps::MakeEmpty(this);
    VARSET_TP              liveInto     = VarSetOps::MakeEmpty(this);
    TreeLifeUpdater<false> lifeUpdater(this);
    VarSetOps::AssignNoCopy(this, compCurLife, VarSetOps::MakeEmpty(this));

    // Also note which GC ref locals have more than one def, for fgWasmSpillRefs.
    VARSET_TP gcRefDefs     = VarSetOps::MakeEmpty(this);
    VARSET_TP gcRefMultiDef = VarSetOps::MakeEmpty(this);
    for (unsigned varIndex = 0; varIndex < lvaTrackedCount; varIndex++)
    {
        LclVarDsc* const varDsc = lvaGetDescByTrackedIndex(varIndex);
        if (varTypeIsGC(varDsc->TypeGet()) && (varDsc->lvIsParam || varDsc->lvIsParamRegTarget))
        {
            VarSetOps::AddElemD(this, gcRefDefs, varIndex);
        }
    }

    for (BasicBlock* const block : Blocks())
    {
        VARSET_TP ehLive = VarSetOps::MakeEmpty(this);
        if (block->HasPotentialEHSuccs(this))
        {
            MemoryKindSet memoryLive = 0;
            fgAddHandlerLiveVars(block, ehLive, memoryLive);
        }

        compCurLifeTree = nullptr;
        VarSetOps::Assign(this, compCurLife, block->bbLiveIn);
        for (GenTree* tree : LIR::AsRange(block))
        {
            if (tree->OperIsLocalStore())
            {
                LclVarDsc* const varDsc = lvaGetDesc(tree->AsLclVarCommon());
                if (varDsc->lvTracked && varTypeIsGC(varDsc->TypeGet()))
                {
                    if (VarSetOps::IsMember(this, gcRefDefs, varDsc->lvVarIndex))
                    {
                        VarSetOps::AddElemD(this, gcRefMultiDef, varDsc->lvVarIndex);
                    }
                    else
                    {
                        VarSetOps::AddElemD(this, gcRefDefs, varDsc->lvVarIndex);
                    }
                }
            }

            // compCurLife should reflect liveness into this tree;
            VarSetOps::Assign(this, liveInto, compCurLife);

            if (treeIsNonExceptGCSafePoint(tree, this))
            {
                VarSetOps::UnionD(this, liveAcrossGC, liveInto);
                DISP_SAFEPOINT("GC safepoint in " FMT_BB ":\n", block, tree, liveInto);
            }
            else if (tree->OperMayThrow(this))
            {
                // All operations which may throw are considered potential GC on safepoints on the exceptional path, as
                // a GC could occur during exception handling before a catch. This includes null checks, divide by zero,
                // and array bounds checks. Only locals still live into the exceptional path need to be considered for
                // EH-only GC safepoints.
                VarSetOps::IntersectionD(this, liveInto, ehLive);
                VarSetOps::UnionD(this, liveAcrossGC, liveInto);
                DISP_SAFEPOINT("EH-Only GC safepoint in " FMT_BB ":\n", block, tree, liveInto);
            }

            lifeUpdater.UpdateLife<false>(tree);
        }

        if (block->KindIs(BBJ_CALLFINALLY))
        {
            // At this point, compCurLife should reflect the set of locals live after all IR trees in the block have
            // been processed. If this block calls a finally funclet, locals which are in bbLiveOut would potentially
            // cross a GC safepoint as well, so account for this.
            BitVec liveAcross = VarSetOps::Intersection(this, compCurLife, block->bbLiveOut);
            VarSetOps::UnionD(this, liveAcrossGC, liveAcross);
        }
    }

    JITDUMP("All Vars Live across GC safepoints:\n");
    JITDUMPEXEC(dumpConvertedVarSet(this, liveAcrossGC));
    JITDUMP("\n");

    // Build our set of candiates from gc-ref typed locals which are not live across a safepoint
    m_wasmGCRefCandidates  = new (this, CMK_WasmGCRefCandidates) BitVec();
    *m_wasmGCRefCandidates = VarSetOps::MakeEmpty(this);
    for (unsigned varIndex = 0; varIndex < lvaTrackedCount; varIndex++)
    {
        LclVarDsc* varDsc = lvaGetDescByTrackedIndex(varIndex);
        if (varTypeIsGC(varDsc->TypeGet()) && !VarSetOps::IsMember(this, liveAcrossGC, varIndex))
        {
            VarSetOps::AddElemD(this, *m_wasmGCRefCandidates, varIndex);
        }
    }

    JITDUMP("Identified GC ref candidates:\n");
    JITDUMPEXEC(dumpConvertedVarSet(this, *m_wasmGCRefCandidates));

    m_wasmGCRefMultiDefs  = new (this, CMK_WasmGCRefCandidates) BitVec();
    *m_wasmGCRefMultiDefs = gcRefMultiDef;

    return PhaseStatus::MODIFIED_NOTHING;
}

PhaseStatus Compiler::fgWasmSpillRefs()
{
    bool anyChanges = false;

    jitstd::vector<GenTree*> defs(getAllocator(CMK_WasmSpillRefs));
    jitstd::vector<unsigned> spillSlotsToZeroAtEndOfBlock(getAllocator(CMK_WasmSpillRefs));

    // Helper to remove used nodes from the defs list when they're no longer meaningfully 'live'. A contained operand is
    //  not itself on the operand stack, so look through it to the operands that are.
    auto removeUses = [](GenTree* op, jitstd::vector<GenTree*>& defs, auto& recurse) -> void {
        if (!op->IsValue())
        {
            return;
        }

        if (op->isContained())
        {
            op->VisitOperands([&recurse, &defs](GenTree* innerOp) {
                recurse(innerOp, defs, recurse);
                return GenTree::VisitResult::Continue;
            });
            return;
        }

        if (!op->TypeIs(TYP_REF, TYP_BYREF))
        {
            return;
        }

        for (size_t i = defs.size(); i > 0; i--)
        {
            if (op == defs[i - 1])
            {
                defs[i - 1] = defs[defs.size() - 1];
                defs.pop_back();
                break;
            }
        }
    };

    for (BasicBlock* const block : Blocks())
    {
        // The defs list should already be empty because we walked all the nodes in the previous block,
        //  which should have led to visiting all uses
        assert(defs.empty());

        // LIR edges cannot span blocks, so we can safely clear the list of live values per-block
        defs.clear();

        if (m_wasmSpillSlots != nullptr)
        {
            // Flag all our spill slot vars as no longer in use so they can be reused in the new block
            for (WasmSpillSlot& slot : *m_wasmSpillSlots)
            {
                slot.inUse = false;
            }
        }

        for (GenTree* tree : LIR::AsRange(block))
        {
            if (tree->IsCall())
            {
                // If we have a call, consume the call's operands from the defs list BEFORE spilling
                // any live refs. This is because a GC-ref node which is only live INTO (and not across) another call
                // does not need extra GC protection. The callee is responsible for ensuring the GC safety of any
                // incoming GC ref args.
                tree->VisitOperands([&removeUses, &defs](GenTree* op) {
                    removeUses(op, defs, removeUses);
                    return GenTree::VisitResult::Continue;
                });

                // For any ref/byref values which are still live at the point of a call and not consumed by the current
                // call, spill them into pinned slots on the stack where the GC can see them so it won't move them.
                // These cases should only be for nested calls like F(x, G()) where x is a GC ref.
                if (!defs.empty() && IsPotentialGCSafePoint(tree))
                {
                    if (m_wasmSpillSlots == nullptr)
                    {
                        m_wasmSpillSlots = new (this, CMK_WasmSpillRefs)
                            jitstd::vector<WasmSpillSlot>(getAllocator(CMK_WasmSpillRefs));
                    }

                    JITDUMP("Spilling %zu live ref(s) for call\n", defs.size());
                    DISPNODE(tree);
                    for (GenTree* def : defs)
                    {
                        JITDUMP("    ");
                        DISPNODE(def);

                        // A read of a single-def local can instead give the local itself an up-to-date
                        // pinned shadow-stack home (write-thru), which costs one store at its def.
                        //
                        // m_wasmGCRefCandidates holds the GC locals that may live only in Wasm locals,
                        // where the GC cannot see them. The register allocator makes every other
                        // enregistered GC local write-thru (see lvWasmGCWriteThru), so removing this
                        // local from the set is what gives it a stack home the GC can see, and no
                        // spill is needed here.
                        if (def->OperIs(GT_LCL_VAR))
                        {
                            LclVarDsc* const dsc = lvaGetDesc(def->AsLclVar());
                            if (dsc->lvTracked && !dsc->IsAddressExposed() &&
                                !VarSetOps::IsMember(this, *m_wasmGCRefMultiDefs, dsc->lvVarIndex))
                            {
                                JITDUMP("    V%02u gets a pinned home instead\n", def->AsLclVar()->GetLclNum());
                                VarSetOps::RemoveElemD(this, *m_wasmGCRefCandidates, dsc->lvVarIndex);
                                continue;
                            }
                        }

                        int spillSlot = -1;
                        // Find an existing spill slot of the right type (byref or ref) that isn't in use
                        for (WasmSpillSlot& slot : *m_wasmSpillSlots)
                        {
                            if (slot.inUse)
                                continue;
                            if (slot.byRef != def->TypeIs(TYP_BYREF))
                                continue;

                            spillSlot  = slot.lclNum;
                            slot.inUse = true;
                            break;
                        }

                        // We didn't find an available spill slot so make a new one
                        if (spillSlot == -1)
                        {
                            spillSlot               = lvaGrabTemp(false DEBUGARG("WasmSpillRefs spill slot"));
                            LclVarDsc* const varDsc = lvaGetDesc(spillSlot);
                            varDsc->lvType          = def->TypeGet();
                            varDsc->lvPinned        = true;
                            varDsc->lvMustInit      = true;
                            lvaSetVarDoNotEnregister(spillSlot DEBUGARG(DoNotEnregisterReason::WasmGCVisibility));
                            WasmSpillSlot slotDesc;
                            slotDesc.lclNum = spillSlot;
                            slotDesc.byRef  = def->TypeIs(TYP_BYREF);
                            slotDesc.inUse  = true;
                            m_wasmSpillSlots->push_back(slotDesc);
                        }

                        GenTreeLclVar* spill  = gtNewStoreLclVarNode(spillSlot, def);
                        GenTreeLclVar* reload = gtNewLclVarNode(spillSlot, def->TypeGet());
                        LIR::Use       use;
                        noway_assert(LIR::AsRange(block).TryGetUse(def, &use));
                        LIR::AsRange(block).InsertAfter(def, spill);
                        LIR::AsRange(block).InsertAfter(spill, reload);
                        use.ReplaceWith(reload);

                        // The user will expect to have child nodes that have the multiply-used flag set, so when
                        //  we replace the expression with the reload node, we need to transfer the flag
                        if (def->gtLIRFlags & LIR::Flags::MultiplyUsed)
                        {
                            JITDUMP("Transferring multiply-used flag from [%06u] to [%06u] for spill\n",
                                    Compiler::dspTreeID(def), Compiler::dspTreeID(reload));
                            def->gtLIRFlags &= ~LIR::Flags::MultiplyUsed;
                            reload->gtLIRFlags |= LIR::Flags::MultiplyUsed;
                        }

                        spillSlotsToZeroAtEndOfBlock.push_back(spillSlot);

                        anyChanges = true;
                    }

                    defs.clear();
                }
            }

            if (tree->isContained())
            {
                continue;
            }

            if (!tree->IsCall())
            {
                // If the tree isn't a call, then we haven't already removed the current tree's operands from the defs
                // list. These operands are no longer meaningfully live so we should remove them now.
                assert(!tree->IsCall() || tree->AsCall()->IsUnmanaged() || tree->AsCall()->IsHelperCall());
                tree->VisitOperands([&removeUses, &defs](GenTree* op) {
                    removeUses(op, defs, removeUses);
                    return GenTree::VisitResult::Continue;
                });
            }

            // We only care about used values, and invariant nodes can't produce movable GC refs, so skip
            //  nodes appropriately
            if (!tree->IsValue() || tree->IsUnusedValue() || tree->IsInvariant() || !tree->TypeIs(TYP_REF, TYP_BYREF))
            {
                continue;
            }

            if (tree->OperIs(GT_LCL_VAR))
            {
                GenTreeLclVarCommon* lclVar = tree->AsLclVarCommon();
                LclVarDsc*           dsc    = lvaGetDesc(lclVar);
                bool                 isRefLocalCandidate =
                    dsc->lvTracked && VarSetOps::IsMember(this, *m_wasmGCRefCandidates, dsc->lvVarIndex);

                // If a value is just a GT_LCL_VAR that isn't address-exposed, by construction we ensure that
                // it won't be mutated between its def (here) and its use (the call that would produce a spill).
                // Locals outside the GC-safe candidate set have pinned stack homes, including write-through
                // candidates. Their reads need no additional spill. Temporary reads of GC-safe candidates still
                // need protection if they are live across a call.
                if (!dsc->IsAddressExposed() && !isRefLocalCandidate)
                {
                    continue;
                }
            }

            // We have a ref sourced from something like a call result or an indirection that hasn't been
            //  spilled yet, so record it for potential spilling at the next call.
            defs.push_back(tree);
        }

        // For the spill slots we used, zero them at the end of the block to avoid keeping objects pinned way longer
        //  than absolutely necessary.
        if (spillSlotsToZeroAtEndOfBlock.size())
        {
            // There's no point in wasting time zeroing slots immediately before a return at the end of the block
            //  since the GC will have no opportunity to inspect the slots. We could potentially do this for throws
            //  too, but it's possible the exception would be caught and the method would continue running
            if (!block->KindIs(BBJ_RETURN))
            {
                for (unsigned lclNum : spillSlotsToZeroAtEndOfBlock)
                {
                    GenTree*   zero  = gtNewZeroConNode(TYP_I_IMPL);
                    GenTree*   store = gtNewStoreLclVarNode(lclNum, zero);
                    LIR::Range range = LIR::SeqTree(this, store);
                    LIR::InsertBeforeTerminator(block, std::move(range));
                }
            }

            spillSlotsToZeroAtEndOfBlock.clear();
        }
    }

    if (m_wasmSpillSlots != nullptr)
    {
        JITDUMP("Total allocated spill slot count was %zu\n", m_wasmSpillSlots->size());
    }
    return anyChanges ? PhaseStatus::MODIFIED_EVERYTHING : PhaseStatus::MODIFIED_NOTHING;
}

#ifdef DEBUG

//------------------------------------------------------------------------
//  fgDumpWasmControlFlow: show (roughly) what the WASM control flow looks like
//
//  Notes:
//    Assumes blocks have been reordered
//
void Compiler::fgDumpWasmControlFlow()
{
    if (!verbose)
    {
        return;
    }

    ArrayStack<WasmInterval*> activeIntervals(getAllocator(CMK_WasmCfgLowering));
    unsigned                  wasmCursor = 0;

    for (BasicBlock* const block : Blocks())
    {
        unsigned const cursor = block->bbPreorderNum;
        JITDUMP("Before " FMT_BB " at %u stack is:", block->bbNum, cursor);

        if (activeIntervals.Empty())
        {
            JITDUMP("empty");
        }
        else
        {
            for (WasmInterval* const interval : activeIntervals.TopDownOrder())
            {
                JITDUMP(" [%u,%u]", interval->Start(), interval->End());
            }
        }
        JITDUMP("\n");

        // Close intervals that end here (at most two, block and/or loop)
        //
        while (!activeIntervals.Empty() && (activeIntervals.Top()->End() == cursor))
        {
            JITDUMP("END    (%u)%s\n", activeIntervals.Top()->End(), activeIntervals.Top()->KindString());
            activeIntervals.Pop();
        }

        if (!activeIntervals.Empty() && activeIntervals.Top()->IsIfElse() &&
            (activeIntervals.Top()->ElseIndex() == cursor))
        {
            JITDUMP("ELSE   (%u)\n", activeIntervals.Top()->End());
        }

        // Open intervals that start here or earlier. An If is opened by the
        // block's conditional branch, and the inner Block of an if/else is not
        // emitted.
        //
        WasmInterval* pendingIf = nullptr;

        if (wasmCursor < fgWasmIntervals->size())
        {
            WasmInterval* interval = fgWasmIntervals->at(wasmCursor);
            WasmInterval* chain    = interval->Chain();

            while (chain->Start() <= cursor)
            {
                wasmCursor++;

                if (interval->IsIf())
                {
                    pendingIf = interval;
                }
                else if (!interval->IsIfInner())
                {
                    JITDUMP("%s (%u)\n", interval->KindString(), interval->End());
                    activeIntervals.Push(interval);
                }

                if (wasmCursor >= fgWasmIntervals->size())
                {
                    break;
                }

                interval = fgWasmIntervals->at(wasmCursor);
                chain    = interval->Chain();
            }
        }

        JITDUMP("  " FMT_BB "\n", block->bbNum);

        // Compute the depth of the block ending at targetNum
        // or (if isBackedge) the loop starting at targetNum
        //
        auto findDepth = [&activeIntervals](unsigned targetNum, bool isBackedge, unsigned& match) {
            int const h = activeIntervals.Height();

            for (int i = 0; i < h; i++)
            {
                WasmInterval* const ii = activeIntervals.Top(i);
                match                  = 0;

                if (isBackedge)
                {
                    // loops bind to start
                    match = ii->Start();
                }
                else
                {
                    // blocks and trys bind to end
                    match = ii->End();
                }

                if ((match == targetNum) && (isBackedge == ii->IsLoop()))
                {
                    return i;
                }
            }

            JITDUMP("Could not find %u%s in active control stack\n", targetNum, isBackedge ? " (backedge)" : "");
            assert(!"Can't find target in control stack");

            return ~0;
        };

        // Determine if a jump to succNum at the end of an if/else then part can
        // instead reach the join via `else` (see CodeGen::genWasmFallsIntoElse).
        //
        auto fallsIntoElse = [&activeIntervals, cursor](unsigned succNum) {
            int const h = activeIntervals.Height();

            for (int i = 0; i < h; i++)
            {
                WasmInterval* const ii = activeIntervals.Top(i);

                if (ii->End() == (cursor + 1))
                {
                    if (ii->IsTry() || ii->IsExnRefWrapper())
                    {
                        return false;
                    }
                    continue;
                }

                return ii->IsIfElse() && (ii->ElseIndex() == (cursor + 1)) && (ii->End() == succNum);
            }

            return false;
        };

        // This somewhat duplicates the logic in WasmSuccessorEnumerator.
        //
        switch (block->GetKind())
        {
            case BBJ_RETURN:
            case BBJ_EHFINALLYRET:
            case BBJ_EHFAULTRET:
            case BBJ_EHFILTERRET:
            case BBJ_EHCATCHRET:
            {
                JITDUMP("RETURN\n");
                break;
            }

            case BBJ_THROW:
            {
                JITDUMP("THROW\n");
                break;
            }

            case BBJ_CALLFINALLY:
            {
                // no-op (implied fall through to tail, if it exists)
                //
                if (!block->isBBCallFinallyPair())
                {
                    JITDUMP("UNREACHED\n");
                }
                break;
            }

            case BBJ_ALWAYS:
            case BBJ_CALLFINALLYRET:
            {
                unsigned const succNum = block->GetTarget()->bbPreorderNum;

                if (succNum == (cursor + 1))
                {
                    JITDUMP("FALLTHROUGH\n");
                }
                else if (fallsIntoElse(succNum))
                {
                    JITDUMP("FALLTHROUGH-else\n");
                }
                else
                {
                    bool const isBackedge = succNum <= cursor;
                    unsigned   blockNum   = 0;
                    unsigned   depth      = findDepth(succNum, isBackedge, blockNum);
                    JITDUMP("BR %d (%u)%s\n", depth, blockNum, isBackedge ? "be" : "");
                }

                break;
            }

            case BBJ_COND:
            {
                const unsigned trueNum  = block->GetTrueTarget()->bbPreorderNum;
                const unsigned falseNum = block->GetFalseTarget()->bbPreorderNum;

                if (trueNum == falseNum)
                {
                    JITDUMP("FALLTHROUGH\n");
                    break;
                }

                if (pendingIf != nullptr)
                {
                    assert(trueNum == (cursor + 1));
                    JITDUMP("%s (%u)\n", pendingIf->KindString(), pendingIf->End());
                    activeIntervals.Push(pendingIf);
                    pendingIf = nullptr;
                    break;
                }

                // If the true target is the next block, we are in a bind, since
                // we need to branch to it, but may not have induced a block.
                //
                // We could anticipate this above and induce a block like we do for switches.
                //
                // Or we can just reverse the branch condition here; I think this should be viable.
                // (eg invoke the core part of optOptimizePostLayout).
                //
                const bool reverseCondition = trueNum == (cursor + 1);

                if (reverseCondition)
                {
                    JITDUMP("FALLTHROUGH-inv\n");
                }
                else
                {
                    bool const isBackedge = trueNum <= cursor;
                    unsigned   blockNum   = 0;
                    unsigned   depth      = findDepth(trueNum, isBackedge, blockNum);
                    JITDUMP("BR_IF %d (%u)%s\n", depth, blockNum, isBackedge ? "be" : "");
                }

                if (falseNum == (cursor + 1))
                {
                    JITDUMP("FALLTHROUGH\n");
                }
                else
                {
                    bool const isBackedge = falseNum <= cursor;
                    unsigned   blockNum   = 0;
                    unsigned   depth      = findDepth(falseNum, isBackedge, blockNum);
                    JITDUMP("BR%s %d (%u)%s\n", reverseCondition ? "_IF-inv" : "", depth, blockNum,
                            isBackedge ? "be" : "");
                }

                break;
            }

            case BBJ_SWITCH:
            {
                BBswtDesc* const desc      = block->GetSwitchTargets();
                unsigned const   caseCount = desc->GetCaseCount();

                // BR_TABLE supports a default case.
                // Wasm lower should not remove it.
                //
                assert(desc->HasDefaultCase());

                if (caseCount == 0)
                {
                    JITDUMP("FALLTHROUGH\n");
                    break;
                }

                JITDUMP("BR_TABLE");

                for (unsigned caseNum = 0; caseNum < caseCount; caseNum++)
                {
                    BasicBlock* const caseTarget    = desc->GetCase(caseNum)->getDestinationBlock();
                    unsigned const    caseTargetNum = caseTarget->bbPreorderNum;

                    bool const isBackedge = caseTargetNum <= cursor;
                    unsigned   blockNum   = 0;
                    unsigned   depth      = findDepth(caseTargetNum, isBackedge, blockNum);
                    JITDUMP("%s %d (%u)%s", caseNum > 0 ? "," : "", depth, blockNum, isBackedge ? "be" : "");
                }

                JITDUMP("\n");
                break;
            }

            default:
            {
                assert(!"Unexpected block kind");
            }
        }

        JITDUMP("\n");
    }

    // We should have closed out all intervals unless there are loops
    // that end at the end of the method.
    //
    while (!activeIntervals.Empty())
    {
        WasmInterval* const i = activeIntervals.Pop();
        JITDUMP("END    (%u)%s\n", i->End(), i->KindString());
    }
}

//------------------------------------------------------------------------
//  fgDumpWasmControlFlowDot: show (roughly) what the WASM control flow looks like
//    using dot markup
//
void Compiler::fgDumpWasmControlFlowDot()
{
    if (!verbose)
    {
        return;
    }

    ArrayStack<WasmInterval*> activeIntervals(getAllocator(CMK_WasmCfgLowering));
    unsigned                  wasmCursor = 0;
    JITDUMP("\ndigraph WASM {\n");

    for (BasicBlock* const block : Blocks())
    {
        unsigned const cursor = block->bbPreorderNum;

        // Close intervals that end here (at most two, block and/or loop)
        //
        while (!activeIntervals.Empty() && (activeIntervals.Top()->End() == cursor))
        {
            JITDUMP("  }\n");
            activeIntervals.Pop();
        }

        // Open intervals that start here
        //
        if (wasmCursor < fgWasmIntervals->size())
        {
            WasmInterval* interval = fgWasmIntervals->at(wasmCursor);
            WasmInterval* chain    = interval->Chain();

            while (chain->Start() <= cursor)
            {
                wasmCursor++;

                // The inner Block of an if/else is not emitted.
                //
                if (!interval->IsIfInner())
                {
                    JITDUMP("  subgraph cluster_%u_%u%s {\n", chain->Start(), interval->End(), interval->KindString());

                    if (interval->IsLoop())
                    {
                        JITDUMP("    color=red;\n");
                    }
                    else if (interval->IsTry())
                    {
                        JITDUMP("    color=blue;\n");
                    }
                    else
                    {
                        JITDUMP("    color=black;\n");
                    }

                    activeIntervals.Push(interval);
                }

                if (wasmCursor >= fgWasmIntervals->size())
                {
                    break;
                }

                interval = fgWasmIntervals->at(wasmCursor);
                chain    = interval->Chain();
            }
        }

        JITDUMP("    " FMT_BB ";\n", block->bbNum);
    }

    // Close remaining intervals
    //
    while (!activeIntervals.Empty())
    {
        activeIntervals.Pop();
        JITDUMP("  }\n");
    }

    // Now list all the branches
    //
    for (BasicBlock* const block : Blocks())
    {
        if (block->KindIs(BBJ_CALLFINALLY))
        {
            if (block->isBBCallFinallyPair())
            {
                JITDUMP("   " FMT_BB " -> " FMT_BB " [style=dotted];\n", block->bbNum, block->Next()->bbNum);
            }
        }
        else
        {
            for (BasicBlock* const succ : block->Succs())
            {
                JITDUMP("   " FMT_BB " -> " FMT_BB ";\n", block->bbNum, succ->bbNum);
            }
        }
    }

    JITDUMP("}\n");
}

#endif // DEBUG

//------------------------------------------------------------------------
// fgWasmEhFlow: make post-catch control flow explicit
//
// Returns:
//    Suitable phase status.
//
// Notes:
//    Wasm must handle post-catch control flow explicitly via codegen,
//    as the runtime cannot directly change the IP of the method.
//
//    So, for methods with catch clauses, we enumerate the sets of catch continuation blocks
//    (blocks with a BBJ_EHCATCHRET pred) per "dispatching" try/catch region, and at the start
//    of the dispatching try we add a conditional branch to a post-try switch that dispatches control to
//    the appropriate continuation block based on the value of a control variable.
//
//    The "dispatching" try region is the innermost try/catch region that is in the same handler
//    region as the continuation -- it is the nearest ancestor try region that can branch directly
//    to the continuation.
//
//    For example, suppose we have a code like the following:
//
//    try { ... }
//    catch {
//       try { ... }
//       catch { ... ;  goto K: }
//    }
//    K:
//
//    and there is an exception raised while the inner try is active, and the runtime determines
//    during its first-pass walk that the inner catch will handle the exception.
//
//    In the second pass the runtime will invoke any fault/finally funclets between the throwing
//    frame and the catching try in the catching frame. Then runtime will execute the catch funclet
//    for the inner catch. Once this finishes, execution should resume at K. To accomplish this, the
//    inner catch sets a control variable `cv` identifying K as the continuation, and the runtime
//    throws a native (javascript) exception when the catch funclet returns.
//
//    Dispatching try blocks will inspire Wasm `try_table`s at entry that will catch this exception.
//    These try_tables will transfer control to post-try dispatch blocks which either transfer control
//    to the continuation or else branch to a post-try rethrow.
//
//    So after this phase, the above will look something like:
//
//    try { if (except) { goto D0; } ... }
//    catch {
//       try { i ... }
//       catch { ... ;  cv = K: }
//       cv = K;
//    }
//    D0:
//        switch (cv) { case K: goto K; default: goto R; }
//        R: rethrow;
//    K:
//
//    Before any catch funclet stores a continuation index, codegen initializes cv to zero.
//    Continuation indices start at one, so all try_table dispatches in the method will go to
//    the rethrow block, which will then rethrow the exception to the next enclosing try.
//
//    Note this setup does not handle the case where the continuation is within the dispatching try,
//    because a try_table cannot branch within itself, and must cover the entire try body. Those cases
//    will need to be handled by establishing "tunneling" through the try entry (TBD).
//    A similar setup will be needed for runtime async, which can also create mid-try continuations
//    reachable from outside the try.
//
//    Codegen will set the control variable in all BBJ_EHCATCHRET blocks. To do this we give each
//    continuation block a method-wide unique index that is dense for the try that will ultimately
//    branch to the continuation.
//
//    Later, during Wasm codegen, we will replace the `if (except)` conditional branch with
//    a Wasm `try_table` that branches to the dispatch block on exception. Thus after invoking
//    a catch funclet, the runtime can cause resumption of control at the dispatch with the control
//    variable set (by the just-executed catch funclet) to steer execution to the proper continuation
//    (possibly involving some number of rethrows).
//
//    In this phase we make the above control flow explicit in the IR so that the switch and the
//    continuations are placed properly in the reverse postorder we will use to generate proper
//    nested Wasm control flow.
//
PhaseStatus Compiler::fgWasmEhFlow()
{
    assert(fgNodeThreading == NodeThreading::LIR);

    // If there is no EH, or no catch handlers, nothing to do.
    //
    bool hasCatch = false;

    for (EHblkDsc* const dsc : EHClauses(this))
    {
        if (dsc->HasCatchHandler())
        {
            hasCatch = true;
            break;
        }
    }

    if (!hasCatch)
    {
        JITDUMP("Method does not have any catch handlers\n");
        return PhaseStatus::MODIFIED_NOTHING;
    }

    // Walk the blocks and collect up the BBJ_EHCATCHRET blocks per "dispatching" region.
    // The dispatching region is the innermost try/catch region that is in the same handler
    // region as the continuation -- it is the nearest ancestor try region that can branch directly
    // to the continuation.
    //
    // Index into this vector via an "unbiased EH index" (0 is EH#00). Note some vector
    // slots will be null after this, as not all EH regions are try/catch, and not all try/catch
    // are innermost mutual protect.
    //
    jitstd::vector<ArrayStack<BasicBlock*>*> catchRetBlocksByTryRegion(compHndBBtabCount, nullptr,
                                                                       getAllocator(CMK_WasmCfgLowering));

    auto getCatchRetBlocksForTryRegion = [&](unsigned tryIndex) -> ArrayStack<BasicBlock*>* {
        ArrayStack<BasicBlock*>* catchRetBlocks = catchRetBlocksByTryRegion[tryIndex];

        if (catchRetBlocks == nullptr)
        {
            catchRetBlocks = new (this, CMK_WasmCfgLowering) ArrayStack<BasicBlock*>(getAllocator(CMK_WasmCfgLowering));
            catchRetBlocksByTryRegion[tryIndex] = catchRetBlocks;
        }

        return catchRetBlocks;
    };

    bool foundCatchRetBlocks = false;

    for (BasicBlock* const block : Blocks())
    {
        if (!block->KindIs(BBJ_EHCATCHRET))
        {
            continue;
        }

        // This is where control resumes after this block executes.
        //
        BasicBlock* const continuationBlock = block->GetTarget();

        // Find the try region associated with the catch
        // (note BBJ_EHCATCHRET is in the handler for the try...)
        //
        assert(block->hasHndIndex());
        unsigned const catchingTryIndex = block->getHndIndex();

        // If this try region is part of a mutual protect set,
        // we want to use the EH region of the innermost try as the "dispatching" try.
        //
        BasicBlock* const dispatchingTryBlock          = ehGetDsc(catchingTryIndex)->ebdTryBeg;
        unsigned const    innermostDispatchingTryIndex = dispatchingTryBlock->getTryIndex();

        JITDUMP("Catchret block " FMT_BB " has continuation " FMT_BB
                "; associated try EH#%02u; dispatching try EH#%02u\n",
                block->bbNum, continuationBlock->bbNum, catchingTryIndex, innermostDispatchingTryIndex);

        assert(EHblkDsc::ebdIsSameTry(ehGetDsc(catchingTryIndex), ehGetDsc(innermostDispatchingTryIndex)));

        // If the continuationBlock is within the dispatching try, we have to bail out for now.
        //
        if (bbInTryRegions(innermostDispatchingTryIndex, continuationBlock))
        {
            JITDUMP("Continuation " FMT_BB " is within dispatching try EH#%02u, marking as catch resumption\n",
                    continuationBlock->bbNum, innermostDispatchingTryIndex);

            fgWasmHasCatchResumptions = true;
        }

        ArrayStack<BasicBlock*>* catchRetBlocks = getCatchRetBlocksForTryRegion(innermostDispatchingTryIndex);

        catchRetBlocks->Push(block);
        foundCatchRetBlocks = true;
    }

    // It's possible that there are no catchrets, if every catch unconditionally throws.
    // If so there is nothing to do, as control cannot resume in this method after a catch.
    //
    if (!foundCatchRetBlocks)
    {
        JITDUMP("No CATCHRETS in this method, so no EH processing needed.");
        return PhaseStatus::MODIFIED_NOTHING;
    }

    // Now give each catchret block a unique number, making sure that each dispatching try's catchrets
    // have consecutive numbers. Make sure no catchret is also a try entry.
    //
    // Start numbering at 1.
    //
    // We hijack the bbPreorderNum to record this info on the blocks.
    //
    unsigned catchRetIndex = 1;
    for (ArrayStack<BasicBlock*>* catchRetBlocks : catchRetBlocksByTryRegion)
    {
        if (catchRetBlocks == nullptr)
        {
            continue;
        }

        for (BasicBlock*& catchRetBlock : catchRetBlocks->TopDownOrder())
        {
            // If this catchret is also a try entry, preemptively split it so that the catchret block
            // identity doesn't change when we split try headers (again) later on.
            //
            if (bbIsTryBeg(catchRetBlock))
            {
                JITDUMP("Preemptively splitting catchret block " FMT_BB " which is also a try entry\n",
                        catchRetBlock->bbNum);
                catchRetBlock = fgSplitBlockAtBeginning(catchRetBlock);
            }

            JITDUMP("Assigning catchret block " FMT_BB " index number %u\n", catchRetBlock->bbNum, catchRetIndex);
            catchRetBlock->bbPreorderNum = catchRetIndex;
            catchRetIndex++;
        }
    }

    // Allocate an exposed int local to hold the catchret number.
    // We do not want any opts acting on this local (eg jump threading)
    //
    unsigned const resumeIPLocalNum      = lvaGrabTemp(true DEBUGARG("Wasm Resume IP"));
    lvaGetDesc(resumeIPLocalNum)->lvType = TYP_INT;
    lvaSetVarAddrExposed(resumeIPLocalNum DEBUGARG(AddressExposedReason::EXTERNALLY_VISIBLE_IMPLICITLY));

    lvaWasmResumeIP = resumeIPLocalNum;

    // Now for each region with continuations, add a branch at region entry that
    // branches to a switch to transfer control to the continuations.
    //
    unsigned regionIndex = 0;
    for (ArrayStack<BasicBlock*>* catchRetBlocks : catchRetBlocksByTryRegion)
    {
        if (catchRetBlocks != nullptr)
        {
            fgWasmEhTransformTry(catchRetBlocks, regionIndex, resumeIPLocalNum);
        }

        regionIndex++;
    }

    // At the end of each catchret block, set the control variable to the appropriate value.
    //
    for (ArrayStack<BasicBlock*>* catchRetBlocks : catchRetBlocksByTryRegion)
    {
        if (catchRetBlocks == nullptr)
        {
            continue;
        }

        for (BasicBlock* const catchRetBlock : catchRetBlocks->TopDownOrder())
        {
            JITDUMP("Setting control variable V%02u to %u in " FMT_BB "\n", resumeIPLocalNum,
                    catchRetBlock->bbPreorderNum, catchRetBlock->bbNum);
            GenTree* const valueNode = gtNewIconNode(catchRetBlock->bbPreorderNum);
            GenTree* const storeNode = gtNewStoreLclVarNode(resumeIPLocalNum, valueNode);

            LIR::Range range = LIR::SeqTree(this, storeNode);
            LIR::InsertBeforeTerminator(catchRetBlock, std::move(range));
        }
    }

    return PhaseStatus::MODIFIED_EVERYTHING;
}

//------------------------------------------------------------------------
// fgWasmEhTransformTry: For a single try region with catch-return continuations,
//    add code that transfers control to the appropriate continuation (or rethrows)
//    after an exception.
//
// Arguments:
//    catchRetBlocks        - the catch-return blocks for this try region
//    regionIndex           - the EH region index of the try
//    resumeIPLocalNum      - the local variable number holding the resume IP
//
void Compiler::fgWasmEhTransformTry(ArrayStack<BasicBlock*>* catchRetBlocks,
                                    unsigned                 regionIndex,
                                    unsigned                 resumeIPLocalNum)
{
    assert(catchRetBlocks->Height() > 0);

    EHblkDsc* const   dsc              = ehGetDsc(regionIndex);
    BasicBlock* const regionEntryBlock = dsc->ebdTryBeg;
    BasicBlock* const regionLastBlock  = dsc->ebdTryLast;

    // Prepare to create a block for the switch and the "rethrow"
    //
    // The switch and rethrow needs to go in the enclosing region for the try,
    // so we need to skip over any mutual protect trys.
    //
    unsigned const enclosingTryIndex = ehTrueEnclosingTryIndex(regionIndex);
    unsigned const enclosingHndIndex = ehGetEnclosingHndIndex(regionIndex);

    // Translate these to the "biased form" for insertion point finding
    //
    unsigned const biasedEnclosingTryIndex =
        enclosingTryIndex == EHblkDsc::NO_ENCLOSING_INDEX ? 0 : (enclosingTryIndex + 1);
    unsigned const biasedEnclosingHndIndex =
        enclosingHndIndex == EHblkDsc::NO_ENCLOSING_INDEX ? 0 : (enclosingHndIndex + 1);

    BasicBlock* const switchBlock =
        fgNewBBinRegion(BBJ_SWITCH, biasedEnclosingTryIndex, biasedEnclosingHndIndex, regionLastBlock);
    BasicBlock* const rethrowBlock =
        fgNewBBinRegion(BBJ_THROW, biasedEnclosingTryIndex, biasedEnclosingHndIndex, switchBlock);

    switchBlock->inheritWeightPercentage(regionEntryBlock, 0);
    rethrowBlock->inheritWeightPercentage(regionEntryBlock, 0);

    // Split the header so we can branch to the switch on exception.
    //
    fgSplitBlockAtBeginning(regionEntryBlock);
    assert(regionEntryBlock->isEmpty());
    assert(regionEntryBlock->KindIs(BBJ_ALWAYS));

    // Capture the edge representing normal control flow into the try.
    //
    FlowEdge* const normalEntryEdge = regionEntryBlock->GetTargetEdge();

    // Insert a branch to the switch block: "branch if exception"
    //
    FlowEdge* const resumptionEdge = fgAddRefPred(switchBlock, regionEntryBlock);
    resumptionEdge->setLikelihood(0);

    regionEntryBlock->SetKind(BBJ_COND);
    regionEntryBlock->SetTrueEdge(resumptionEdge);
    regionEntryBlock->SetFalseEdge(normalEntryEdge);

    // Create the IR for the branch block.
    // Use the special wasm GT_WASM_JEXCEPT here.
    //
    GenTree* const jumpNode = new (this, GT_WASM_JEXCEPT) GenTree(GT_WASM_JEXCEPT, TYP_VOID);
    {
        LIR::Range range = LIR::SeqTree(this, jumpNode);
        LIR::AsRange(regionEntryBlock).InsertAtEnd(std::move(range));
    }

    // Create the IR for the switch block.
    //
    unsigned const caseCount  = catchRetBlocks->Height() + 1;
    unsigned const caseBias   = catchRetBlocks->Top()->bbPreorderNum;
    unsigned       caseNumber = 0;

    JITDUMP("Dispatch switch block is " FMT_BB "; %u cases\n", switchBlock->bbNum, caseCount);

    // Fill in the case info
    //
    FlowEdge** const cases = new (this, CMK_FlowEdge) FlowEdge*[caseCount];
    for (unsigned i = 0; i < caseCount; i++)
    {
        cases[i] = nullptr;
    }

    // Track the unique reset pad and edge per continuation block. When many cases share the
    // same continuation (e.g. a large mutual-protect catch set whose handlers
    // all `leave` to the same target) this avoids an O(N^2) cost in
    // fgAddRefPred (which must do an O(preds) scan of the destination's
    // pred list per call) -- we just bump dup counts directly for duplicates.
    //
    BlockToBlockMap    resumePads(getAllocator(CMK_FlowEdge));
    BlockToFlowEdgeMap continuationEdges(getAllocator(CMK_FlowEdge));
    bool const         verifyGCModeTransitions =
        IsReadyToRun() && opts.jitFlags->IsSet(JitFlags::JIT_FLAG_VERIFY_GC_MODE_TRANSITIONS);

    for (BasicBlock* const catchRetBlock : catchRetBlocks->TopDownOrder())
    {
        assert(catchRetBlock->KindIs(BBJ_EHCATCHRET));
        BasicBlock* const continuation = catchRetBlock->GetTarget();
        unsigned const    caseIndex    = catchRetBlock->bbPreorderNum;
        assert(caseIndex >= caseBias);
        unsigned const biasedCaseIndex = caseIndex - caseBias;
        assert(biasedCaseIndex < caseCount);

        JITDUMP("  case %u: " FMT_BB "\n", biasedCaseIndex, continuation->bbNum);

        BasicBlock* resumePad;
        FlowEdge*   caseEdge;
        if (resumePads.Lookup(continuation, &resumePad))
        {
            // Edge from switchBlock to this continuation already exists; just
            // bump the dup count (and the destination's ref count) instead of
            // doing another linear pred-list scan via fgAddRefPred.
            //
            bool const found = continuationEdges.Lookup(continuation, &caseEdge);
            assert(found);
            caseEdge->incrementDupCount();
            resumePad->bbRefs++;
        }
        else
        {
            // Clear the resume IP only after this try has accepted the resumption.
            // A nonmatching inner try must preserve the value for an enclosing try.
            //
            resumePad = fgNewBBafter(BBJ_ALWAYS, switchBlock, /* extendRegion */ false);
            // Keep the pad in the switch's region; the edge into the continuation is
            // repaired by fgWasmRepairTryEntries when it enters a try region.
            resumePad->copyEHRegion(switchBlock);
            resumePad->inheritWeightPercentage(switchBlock, 0);
            if (bbInTryRegions(regionIndex, continuation))
            {
                resumePad->SetFlags(BBF_CATCH_RESUMPTION);
            }

            FlowEdge* const padEdge = fgAddRefPred(continuation, resumePad);
            padEdge->setLikelihood(1.0);
            resumePad->SetTargetEdge(padEdge);

            GenTree* const zero  = gtNewIconNode(0, TYP_INT);
            GenTree* const store = gtNewStoreLclVarNode(resumeIPLocalNum, zero);
            LIR::Range     range = LIR::SeqTree(this, store);
            LIR::AsRange(resumePad).InsertAtEnd(std::move(range));

            if (verifyGCModeTransitions)
            {
                // Reaching this pad means this dispatcher accepted the resumption. A nonmatching
                // inner dispatcher takes the rethrow edge and must leave transitions forbidden.
                GenTree* resumeAfterCatch = gtNewHelperCallNode(CORINFO_HELP_JIT_RESUME_AFTER_CATCH, TYP_VOID);
                resumeAfterCatch          = fgMorphCall(resumeAfterCatch->AsCall());
                gtSetEvalOrder(resumeAfterCatch);
                LIR::AsRange(resumePad).InsertAtEnd(LIR::SeqTree(this, resumeAfterCatch));
            }

            resumePads.Set(continuation, resumePad);

            caseEdge = fgAddRefPred(resumePad, switchBlock);
            continuationEdges.Set(continuation, caseEdge);

            // We only get here on exception
            caseEdge->setLikelihood(0);

            JITDUMP("Resume pad " FMT_BB " for " FMT_BB "\n", resumePad->bbNum, continuation->bbNum);
        }

        assert(cases[biasedCaseIndex] == nullptr);
        cases[biasedCaseIndex] = caseEdge;
        caseNumber++;
    }

    // The "default" case of the switch goes to the rethrow block.
    // Likelihoods here are unclear since all this code is only reachable via
    // exception, so we just set the rethrow case to be 1.0.
    //
    FlowEdge* const rethrowCaseEdge = fgAddRefPred(rethrowBlock, switchBlock);
    rethrowCaseEdge->setLikelihood(1.0);

    JITDUMP("  case %u: " FMT_BB " [default]\n", caseNumber, rethrowBlock->bbNum);
    cases[caseNumber++] = rethrowCaseEdge;

    assert(caseNumber == caseCount);

    // Determine the number of unique successors.
    //
    unsigned succCount = 0;

    BitVecTraits bitVecTraits(fgBBNumMax + 1, this);
    BitVec       succBlocks(BitVecOps::MakeEmpty(&bitVecTraits));
    for (BasicBlock* const catchRetBlock : catchRetBlocks->TopDownOrder())
    {
        BasicBlock* const continuation = catchRetBlock->GetTarget();
        BasicBlock*       resumePad;
        bool const        found = resumePads.Lookup(continuation, &resumePad);
        assert(found);
        if (BitVecOps::TryAddElemD(&bitVecTraits, succBlocks, resumePad->bbNum))
        {
            succCount++;
        }
    }

    if (BitVecOps::TryAddElemD(&bitVecTraits, succBlocks, rethrowBlock->bbNum))
    {
        succCount++;
    }

    unsigned succNumber = 0;

    // Fill in unique successor info
    //
    FlowEdge** const succs = new (this, CMK_FlowEdge) FlowEdge*[succCount];
    BitVecOps::ClearD(&bitVecTraits, succBlocks);

    for (BasicBlock* const catchRetBlock : catchRetBlocks->TopDownOrder())
    {
        BasicBlock* const continuation = catchRetBlock->GetTarget();
        BasicBlock*       resumePad;
        bool const        foundPad = resumePads.Lookup(continuation, &resumePad);
        assert(foundPad);
        if (BitVecOps::TryAddElemD(&bitVecTraits, succBlocks, resumePad->bbNum))
        {
            FlowEdge*  edge  = nullptr;
            bool const found = continuationEdges.Lookup(continuation, &edge);
            assert(found);
            succs[succNumber] = edge;
            succNumber++;
        }
    }

    if (BitVecOps::TryAddElemD(&bitVecTraits, succBlocks, rethrowBlock->bbNum))
    {
        succs[succNumber] = rethrowCaseEdge;
        succNumber++;
    }

    assert(succNumber == succCount);

    // Install the switch info on the switch block.
    //
    BBswtDesc* const swtDesc = new (this, CMK_BasicBlock) BBswtDesc(succs, succCount, cases, caseCount, true);
    switchBlock->SetSwitch(swtDesc);
    switchBlock->SetFlags(BBF_CATCH_RESUMPTION);

    // Build the IR for the switch
    //
    GenTree* const biasValue          = gtNewIconNode(caseBias);
    GenTree* const controlVar2        = gtNewLclvNode(resumeIPLocalNum, TYP_INT);
    GenTree* const adjustedControlVar = gtNewOperNode(GT_SUB, TYP_INT, controlVar2, biasValue);
    GenTree* const switchNode         = gtNewOperNode(GT_SWITCH, TYP_VOID, adjustedControlVar);
    {
        LIR::Range range = LIR::SeqTree(this, switchNode);
        LIR::AsRange(switchBlock).InsertAtEnd(std::move(range));
    }

    // Build the IR for the rethrow block.
    //
    GenTree* const rethrowNode = new (this, GT_WASM_THROW_REF) GenTree(GT_WASM_THROW_REF, TYP_VOID);
    {
        LIR::Range range = LIR::SeqTree(this, rethrowNode);
        LIR::AsRange(rethrowBlock).InsertAtEnd(std::move(range));
    }
}

//-----------------------------------------------------------------------------
// fgWasmProfInstrument: insert EventPipe CPU-sampling samplepoints
//
// Returns:
//   suitable phase status
//
// Notes:
//   Mirrors the interpreter's INTOP_PROF_SAMPLEPOINT placement (see
//   src/coreclr/interpreter/compiler.cpp): one samplepoint at method entry and
//   one on every loop back-edge. Emitted only for methods matching the
//   WasmPerformanceInstrumentation MethodSet filter (same key the interpreter
//   uses, so both engines share the filter and the runtime skip counter).
//
//   Each samplepoint is a call to CORINFO_HELP_WASM_PROF_SAMPLEPOINT. The later
//   fgWasmVirtualIP phase inserts its per-block Virtual IP store ahead of the
//   samplepoint, giving the cooperative stack walk a correct Virtual IP.
//
PhaseStatus Compiler::fgWasmProfInstrument()
{
    // Codegen only supports single-threaded wasm today; the shared runtime skip
    // counter and cooperative sampling both assume PERFTRACING_DISABLE_THREADS.
    assert(!WASM_THREAD_SUPPORT);

    if (!JitConfig.WasmPerformanceInstrumentation().contains(info.compMethodHnd, info.compClassHnd,
                                                             &info.compMethodInfo->args))
    {
        return PhaseStatus::MODIFIED_NOTHING;
    }

    auto insertSamplepoint = [this](BasicBlock* block) {
        GenTree* samplepoint = gtNewHelperCallNode(CORINFO_HELP_WASM_PROF_SAMPLEPOINT, TYP_VOID);
        samplepoint          = fgMorphCall(samplepoint->AsCall());
        gtSetEvalOrder(samplepoint);

        LIR::Range& range = LIR::AsRange(block);
        if ((block == fgFirstBB) && opts.IsReversePInvoke())
        {
            // Sampling must run in cooperative mode, after the reverse P/Invoke transition.
            GenTree* insertAfter = nullptr;
            for (GenTree* node : range)
            {
                if (node->IsHelperCall(CORINFO_HELP_JIT_REVERSE_PINVOKE_ENTER) ||
                    node->IsHelperCall(CORINFO_HELP_JIT_REVERSE_PINVOKE_ENTER_TRACK_TRANSITIONS))
                {
                    insertAfter = node;
                    break;
                }
            }

            noway_assert(insertAfter != nullptr);
            range.InsertAfter(insertAfter, LIR::SeqTree(this, samplepoint));
        }
        else
        {
            range.InsertBefore(range.FirstNonCatchArgNode(), LIR::SeqTree(this, samplepoint));
        }
    };

    unsigned samplepointsAdded = 0;

    // Use the Wasm graph: EH resumptions are explicit by this phase, while modeled
    // two-pass EH edges can form cycles that are not executable loops.
    // Unlike fgHasCycleWithoutGCSafePoint we do NOT skip BBF_GC_SAFE_POINT blocks.
    FgWasm                  fgWasm(this);
    bool                    hasBlocksOnlyReachableViaEH = false;
    FlowGraphDfsTree* const dfsTree                     = fgWasm.WasmDfs(hasBlocksOnlyReachableViaEH);
    if (hasBlocksOnlyReachableViaEH)
    {
        return PhaseStatus::MODIFIED_NOTHING;
    }
    BitVecTraits traits = dfsTree->PostOrderTraits();
    BitVec       samplepointBlocks(BitVecOps::MakeEmpty(&traits));

    // Method entry.
    BitVecOps::AddElemD(&traits, samplepointBlocks, fgFirstBB->bbPostorderNum);

    for (unsigned i = 0; i < dfsTree->GetPostOrderCount(); i++)
    {
        BasicBlock* const source = dfsTree->GetPostOrder(i);
        FgWasm::VisitWasmSuccs(this, source, [&](BasicBlock* target) {
            assert(dfsTree->Contains(target));
            if (dfsTree->IsAncestor(target, source))
            {
                BitVecOps::AddElemD(&traits, samplepointBlocks, target->bbPostorderNum);
            }

            return BasicBlockVisit::Continue;
        });
    }

    BitVecOps::VisitBits(&traits, samplepointBlocks, [&](unsigned postorderNum) {
        insertSamplepoint(dfsTree->GetPostOrder(postorderNum));
        samplepointsAdded++;
        return true;
    });

    JITDUMP("Added %u Wasm profiler samplepoint(s)\n", samplepointsAdded);
    return (samplepointsAdded > 0) ? PhaseStatus::MODIFIED_EVERYTHING : PhaseStatus::MODIFIED_NOTHING;
}

//-----------------------------------------------------------------------------
// fgWasmForwardLocalCopies: forward single-use local-to-local copies, and
//   rematerialize single-use locals holding invariant values.
//
// Returns:
//   suitable phase status
//
// Notes:
//   Rewrites "STORE_LCL_VAR<tmp>(LCL_VAR<src>) ... LCL_VAR<tmp>" into a use of
//   "src" when "tmp" has no other references and "src" is not redefined in
//   between. CSE commonly leaves such copies behind in place of morph argument
//   temps. The Wasm register allocator gives every candidate its own local and
//   does not coalesce, so each copy would otherwise cost a local.get/local.set
//   pair and a local.
//
//   Single-use locals holding constants or invariant loads are handled first,
//   by fgWasmRematerializeInvariantLocals.
//
//   Only blocks recorded by lowering are visited. This runs after late liveness
//   so that ref counts are exact, and keeps last-use flags up to date.
//
PhaseStatus Compiler::fgWasmForwardLocalCopies()
{
    if (!opts.OptimizationEnabled() || !backendRequiresLocalVarLifetimes())
    {
        return PhaseStatus::MODIFIED_NOTHING;
    }

    bool modified = fgWasmRematerializeInvariantLocals();

    if (m_wasmLocalCopyBlocks == nullptr)
    {
        return modified ? PhaseStatus::MODIFIED_EVERYTHING : PhaseStatus::MODIFIED_NOTHING;
    }

    struct PendingCopy
    {
        GenTreeLclVar* Store;
        unsigned       SrcLclNum;
        // The latest read of "src" marked as its last use, if any.
        GenTree* SrcLastUse;
    };

    // GC refs are excluded: forwarding could extend a wasm-local GC ref's lifetime across a safepoint.
    auto isCopyableType = [](var_types type) {
        return varTypeIsEnregisterable(type) && !varTypeIsStruct(type) && !varTypeIsGC(type) && !varTypeIsSmall(type);
    };

    // Locals with defs not visible as local stores in IR. Implicitly referenced locals include
    // the shadow stack pointer, which LCLHEAP updates.
    auto hasHiddenDefs = [this](LclVarDsc* varDsc) {
        if (varDsc->lvIsStructField)
        {
            LclVarDsc* parentDsc = lvaGetDesc(varDsc->lvParentLcl);
            if (parentDsc->IsAddressExposed())
            {
                return true;
            }
        }

        return varDsc->lvImplicitlyReferenced || varDsc->IsAddressExposed() || varDsc->lvPromoted;
    };

    // Capping the pending set bounds the per-node scans, keeping the phase linear in the size of the
    // visited blocks. Calls with many arguments can have one pending copy per argument.
    const int               maxPendingCopies = 256;
    ArrayStack<PendingCopy> pending(getAllocator(CMK_Lower));
    auto                    removePending = [&pending](int index) {
        pending.BottomRef(index) = pending.Top();
        pending.Pop();
    };

    for (BasicBlock* const block : m_wasmLocalCopyBlocks->BottomUpOrder())
    {
        if (block->HasFlag(BBF_REMOVED))
        {
            continue;
        }

        LIR::Range& range = LIR::AsRange(block);
        pending.Reset();

        for (GenTree* node : range)
        {
            if (pending.Height() != 0)
            {
                if (node->OperIs(GT_LCL_VAR) && !node->isContained())
                {
                    unsigned lclNum = node->AsLclVar()->GetLclNum();
                    for (int i = 0; i < pending.Height(); i++)
                    {
                        PendingCopy& copy = pending.BottomRef(i);
                        if ((copy.SrcLclNum == lclNum) && node->HasLastUse())
                        {
                            copy.SrcLastUse = node;
                            continue;
                        }

                        if ((copy.Store->GetLclNum() != lclNum) || (node->TypeGet() != copy.Store->TypeGet()))
                        {
                            continue;
                        }

                        JITDUMP("Forwarding V%02u into [%06u] in place of single-use copy V%02u [%06u]\n",
                                copy.SrcLclNum, dspTreeID(node), lclNum, dspTreeID(copy.Store));

                        // "src" is now read here; move its last-use flag here if it died earlier.
                        node->gtFlags &= ~GTF_VAR_DEATH;
                        if (copy.SrcLastUse != nullptr)
                        {
                            copy.SrcLastUse->gtFlags &= ~GTF_VAR_DEATH;
                            node->gtFlags |= GTF_VAR_DEATH;
                        }

                        range.Remove(copy.Store->Data());
                        range.Remove(copy.Store);
                        node->AsLclVar()->SetLclNum(copy.SrcLclNum);
                        node->AsLclVar()->SetSsaNum(SsaConfig::RESERVED_SSA_NUM);

                        LclVarDsc* tmpDsc = lvaGetDesc(lclNum);
                        tmpDsc->setLvRefCnt(0);
                        tmpDsc->setLvRefCntWtd(0);

                        const unsigned srcLclNum = copy.SrcLclNum;
                        removePending(i);

                        // This is now the latest read of "src" for other pending copies of it.
                        if (node->HasLastUse())
                        {
                            for (int j = 0; j < pending.Height(); j++)
                            {
                                if (pending.Bottom(j).SrcLclNum == srcLclNum)
                                {
                                    pending.BottomRef(j).SrcLastUse = node;
                                }
                            }
                        }

                        modified = true;
                        break;
                    }
                }
                else if (node->OperIs(GT_LCL_ADDR))
                {
                    unsigned lclNum = node->AsLclVarCommon()->GetLclNum();
                    for (int i = pending.Height() - 1; i >= 0; i--)
                    {
                        if (pending.Bottom(i).SrcLclNum == lclNum)
                        {
                            removePending(i);
                        }
                    }
                }

                node->VisitLogicalLocalDefs(this, [&](const auto& def) {
                    for (int i = pending.Height() - 1; i >= 0; i--)
                    {
                        if (pending.Bottom(i).SrcLclNum == def.GetLclNum())
                        {
                            removePending(i);
                        }
                    }
                    return GenTree::VisitResult::Continue;
                });
            }

            if (!node->OperIs(GT_STORE_LCL_VAR) || (pending.Height() >= maxPendingCopies))
            {
                continue;
            }

            GenTreeLclVar* store   = node->AsLclVar();
            GenTree*       srcNode = store->Data();
            if (!srcNode->OperIs(GT_LCL_VAR) || srcNode->isContained() ||
                ((srcNode->gtLIRFlags & LIR::Flags::MultiplyUsed) != 0))
            {
                continue;
            }

            unsigned   tmpLclNum = store->GetLclNum();
            unsigned   srcLclNum = srcNode->AsLclVar()->GetLclNum();
            LclVarDsc* tmpDsc    = lvaGetDesc(tmpLclNum);
            LclVarDsc* srcDsc    = lvaGetDesc(srcLclNum);
            var_types  type      = tmpDsc->TypeGet();

            if ((tmpLclNum == srcLclNum) || (tmpDsc->lvRefCnt() != 2) || tmpDsc->lvIsParam || tmpDsc->lvIsStructField ||
                tmpDsc->lvIsOSRLocal || hasHiddenDefs(tmpDsc) || hasHiddenDefs(srcDsc) || !isCopyableType(type) ||
                (srcDsc->TypeGet() != type) || (store->TypeGet() != type) || (srcNode->TypeGet() != type))
            {
                continue;
            }

            pending.Push({store, srcLclNum, srcNode->HasLastUse() ? srcNode : nullptr});
        }
    }

    return modified ? PhaseStatus::MODIFIED_EVERYTHING : PhaseStatus::MODIFIED_NOTHING;
}

//-----------------------------------------------------------------------------
// fgWasmIsRematerializableValue: check whether a value can be evaluated
//   anywhere without changing its result or faulting.
//
// Arguments:
//   node - the value
//
// Returns:
//   true if the node is a constant, or an invariant, non-faulting load of
//   an invariant address (such as a ReadyToRun handle)
//
bool Compiler::fgWasmIsRematerializableValue(GenTree* node)
{
    if (node->OperIsConst())
    {
        return true;
    }

    // Volatile loads have ordering side effects and must not move.
    const GenTreeFlags invariantLoad = GTF_IND_INVARIANT | GTF_IND_NONFAULTING;
    const GenTreeFlags unmovable     = GTF_SIDE_EFFECT | GTF_ORDER_SIDEEFF | GTF_IND_VOLATILE;
    return node->OperIs(GT_IND) && ((node->gtFlags & invariantLoad) == invariantLoad) &&
           ((node->gtFlags & unmovable) == 0) && node->AsIndir()->Addr()->IsInvariant();
}

//-----------------------------------------------------------------------------
// fgWasmRematerializeInvariantLocals: move invariant values to the single
//   use of the local they are stored to.
//
// Returns:
//   true if the IR was modified
//
// Notes:
//   Statement splitting, CSE and morph can leave "STORE_LCL_VAR<tmp>(V) ... LCL_VAR<tmp>"
//   where V is a constant or an invariant load (see fgWasmIsRematerializableValue).
//   Evaluating V at the use instead saves the store, the load of "tmp" and a Wasm local.
//
//   The def and use may be in different blocks. "tmp" must not be live into the method
//   or a handler, so the single def reaches the use on every path. Uses in blocks with
//   a higher weight than the def are skipped, so that hoisted values stay hoisted.
//
//   Runs after late liveness, so ref counts are exact.
//
bool Compiler::fgWasmRematerializeInvariantLocals()
{
    if (m_wasmRematBlocks == nullptr)
    {
        return false;
    }

    struct Candidate
    {
        BasicBlock*    Block;
        GenTreeLclVar* Store;
    };

    using CandidateMap = JitHashTable<unsigned, JitSmallPrimitiveKeyFuncs<unsigned>, Candidate>;

    CandidateMap candidates(getAllocator(CMK_Lower));

    // Locals live into the method entry or any handler entry.
    VARSET_TP liveIntoEntries(VarSetOps::MakeCopy(this, fgFirstBB->bbLiveIn));
    for (EHblkDsc* const HBtab : EHClauses(this))
    {
        VarSetOps::UnionD(this, liveIntoEntries, HBtab->ebdHndBeg->bbLiveIn);
        if (HBtab->HasFilter())
        {
            VarSetOps::UnionD(this, liveIntoEntries, HBtab->ebdFilter->bbLiveIn);
        }
    }

    for (BasicBlock* const block : m_wasmRematBlocks->BottomUpOrder())
    {
        if (block->HasFlag(BBF_REMOVED))
        {
            continue;
        }

        for (GenTree* const node : LIR::AsRange(block))
        {
            if (!node->OperIs(GT_STORE_LCL_VAR))
            {
                continue;
            }

            GenTreeLclVar* const store = node->AsLclVar();
            GenTree* const       value = store->Data();
            if (!fgWasmIsRematerializableValue(value) || ((value->gtLIRFlags & LIR::Flags::MultiplyUsed) != 0))
            {
                continue;
            }

            LclVarDsc* const dsc  = lvaGetDesc(store);
            var_types const  type = dsc->TypeGet();

            // GC refs are excluded to keep GC reporting of Wasm locals unchanged.
            if ((dsc->lvRefCnt() != 2) || !dsc->lvTracked || dsc->lvIsParam || dsc->lvIsStructField ||
                dsc->lvIsOSRLocal || dsc->lvPromoted || dsc->IsAddressExposed() || dsc->lvImplicitlyReferenced ||
                !varTypeIsEnregisterable(type) || varTypeIsStruct(type) || varTypeIsGC(type) || varTypeIsSmall(type) ||
                (store->TypeGet() != type) || (genActualType(value) != type) ||
                VarSetOps::IsMember(this, liveIntoEntries, dsc->lvVarIndex))
            {
                continue;
            }

            candidates.Set(store->GetLclNum(), {block, store}, CandidateMap::Overwrite);
        }
    }

    if (candidates.GetCount() == 0)
    {
        return false;
    }

    VARSET_TP removed(VarSetOps::MakeEmpty(this));
    bool      modified = false;

    for (BasicBlock* const block : Blocks())
    {
        if (candidates.GetCount() == 0)
        {
            break;
        }

        LIR::Range& range = LIR::AsRange(block);
        for (GenTree* node = range.FirstNode(); (node != nullptr) && (candidates.GetCount() != 0);)
        {
            GenTree* const next = node->gtNext;
            Candidate      candidate;

            if (node->OperIs(GT_LCL_VAR) && !node->isContained() &&
                candidates.Lookup(node->AsLclVar()->GetLclNum(), &candidate) &&
                (block->bbWeight <= candidate.Block->bbWeight) && (node->TypeGet() == candidate.Store->TypeGet()))
            {
                LIR::Range&        defRange   = LIR::AsRange(candidate.Block);
                GenTree*           value      = candidate.Store->Data();
                bool               isClosed   = false;
                LIR::ReadOnlyRange valueRange = defRange.GetTreeRange(value, &isClosed);
                LIR::Use           use;

                if (isClosed && range.TryGetUse(node, &use))
                {
                    unsigned const lclNum = node->AsLclVar()->GetLclNum();
                    JITDUMP("Rematerializing [%06u] from " FMT_BB " at [%06u] in " FMT_BB
                            " in place of single-use V%02u\n",
                            dspTreeID(value), candidate.Block->bbNum, dspTreeID(node), block->bbNum, lclNum);

                    defRange.Remove(candidate.Store);
                    LIR::Range moved = defRange.Remove(std::move(valueRange));
                    range.InsertBefore(node, std::move(moved));

                    value->gtLIRFlags |= (node->gtLIRFlags & LIR::Flags::MultiplyUsed);
                    use.ReplaceWith(value);
                    range.Remove(node);

                    LclVarDsc* const dsc = lvaGetDesc(lclNum);
                    dsc->setLvRefCnt(0);
                    dsc->setLvRefCntWtd(0);
                    VarSetOps::AddElemD(this, removed, dsc->lvVarIndex);
                    candidates.Remove(lclNum);
                    modified = true;
                }
            }

            node = next;
        }
    }

    if (modified)
    {
        // The rematerialized locals are no longer live anywhere.
        for (BasicBlock* const block : Blocks())
        {
            VarSetOps::DiffD(this, block->bbLiveIn, removed);
            VarSetOps::DiffD(this, block->bbLiveOut, removed);
        }
    }

    return modified;
}

//-----------------------------------------------------------------------------
// fgWasmMayEmitCall: determine if codegen may emit a call for this method
//
// Returns:
//   true if any node may be emitted as a call
//
// Notes:
//   Must cover every codegen path that calls ensureCurrentFuncIsUnwindable.
//   EH and inline throw helpers (debuggable code) are not handled here;
//   callers must exclude those cases.
//
bool Compiler::fgWasmMayEmitCall()
{
    assert(compHndBBtabCount == 0);
    assert(fgUseThrowHelperBlocks());

    for (BasicBlock* const block : Blocks())
    {
        for (GenTree* const node : LIR::AsRange(block))
        {
            switch (node->OperGet())
            {
                case GT_CALL:
                case GT_LCLHEAP:
                    return true;

                case GT_STOREIND:
                    if (codeGen->gcInfo.gcIsWriteBarrierStoreIndNode(node->AsStoreInd()))
                    {
                        return true;
                    }
                    break;

                case GT_STORE_BLK:
                {
                    // Only the native opcode and loop forms avoid write barrier helper calls.
                    GenTreeBlk* const blk = node->AsBlk();
                    if ((blk->gtBlkOpKind != GenTreeBlk::BlkOpKindNativeOpcode) &&
                        (blk->gtBlkOpKind != GenTreeBlk::BlkOpKindLoop))
                    {
                        return true;
                    }
                    break;
                }

                default:
                    break;
            }
        }
    }

    return false;
}

//-----------------------------------------------------------------------------
// fgWasmVirtualIP: set up virtual IP mapping for EH and calls
//
// Returns:
//   suitable phase status
//
// Notes:
//   We run this before fgWasmControlFlow, so that a linear walk of the
//   blocks enumerates all the calls and regions in properly nested order.
//
PhaseStatus Compiler::fgWasmVirtualIP()
{
    unsigned virtualIP    = 0;
    unsigned updatesAdded = 0;

    // Prefill the EH data fields that are not dependent on the Virtual IP.
    //
    // Note this and subsequent accesses to the clause info must respect
    // the order in which clauses will be reported to the VM, not the order
    // in the compHndBBtab.
    //
    EHClauseInfo* clauses = nullptr;

    if (compHndBBtabCount > 0)
    {
        clauses = new (this, CMK_WasmEH) EHClauseInfo[compHndBBtabCount];

        for (unsigned XTnum = 0; XTnum < compHndBBtabCount; XTnum++)
        {
            EHblkDsc* const dsc = ehGetDsc(XTnum);

            CORINFO_EH_CLAUSE clause;
            clause.ClassToken    = dsc->HasFilter() ? 0 : dsc->ebdTyp;
            clause.Flags         = ToCORINFO_EH_CLAUSE_FLAGS(dsc->ebdHandlerType);
            clause.TryOffset     = 0;
            clause.TryLength     = 0;
            clause.HandlerOffset = 0;
            clause.HandlerLength = 0;

            unsigned const vmIndex = compEHTabOrderToVMClauseOrder[XTnum];

            clauses[vmIndex] = {clause, dsc};
        }
    }

    fgWasmEHInfo = clauses;

    // Get the local num For the Virtual IP.
    // Create it if needed.
    //
    auto getVirtualIPLclNum = [&]() {
        if (lvaWasmVirtualIP != BAD_VAR_NUM)
        {
            return lvaWasmVirtualIP;
        }

        lvaWasmVirtualIP                                     = lvaGrabTemp(true DEBUGARG("Wasm Virtual IP"));
        lvaGetDesc(lvaWasmVirtualIP)->lvType                 = TYP_INT;
        lvaGetDesc(lvaWasmVirtualIP)->lvImplicitlyReferenced = true;
        lvaSetVarAddrExposed(lvaWasmVirtualIP DEBUGARG(AddressExposedReason::EXTERNALLY_VISIBLE_IMPLICITLY));

        // We'll also need a local for the function index, so create it now as well.
        //
        lvaWasmFunctionIndex                                     = lvaGrabTemp(true DEBUGARG("Wasm Function Index"));
        lvaGetDesc(lvaWasmFunctionIndex)->lvType                 = TYP_INT;
        lvaGetDesc(lvaWasmFunctionIndex)->lvImplicitlyReferenced = true;
        lvaSetVarAddrExposed(lvaWasmFunctionIndex DEBUGARG(AddressExposedReason::EXTERNALLY_VISIBLE_IMPLICITLY));

        return lvaWasmVirtualIP;
    };

    // Insert code to update the virtual IP on the stack frame before `beforeNode`.
    // If `beforeNode` is null, insert at the start of the block.
    //
    // In funclet regions we update $sp[4] (on the funclet frame)
    // by storing indirect through the SP local sym. This sym reference
    // will be translated by RA to refer to the funclet's $sp.
    //
    // In the main method we update the VirtualIP local
    // (which will end up at $fp[4]).
    //
    auto updateVirtualIPOnFrame = [&](FuncInfoDsc* func, BasicBlock* block, unsigned vipValue,
                                      GenTree* beforeNode = nullptr) {
        const unsigned virtualIPlclNum = getVirtualIPLclNum();
        GenTree* const virtualIPValue  = gtNewIconNode(vipValue);
        GenTree*       setVirtualIP    = nullptr;

        if (func->IsFunclet())
        {
            func->ensureUnwindableFrame(this);

            GenTree* const spLocal = gtNewLclVarNode(lvaWasmSpArg, TYP_I_IMPL);
            GenTree* const virtualIPslotAddr =
                gtNewOperNode(GT_ADD, TYP_I_IMPL, spLocal, gtNewIconNode(TARGET_POINTER_SIZE));
            GenTreeFlags indirFlags = GTF_IND_NONFAULTING | GTF_IND_TGT_NOT_HEAP;
            setVirtualIP            = gtNewStoreIndNode(TYP_INT, virtualIPslotAddr, virtualIPValue, indirFlags);
        }
        else
        {
            setVirtualIP = gtNewStoreLclVarNode(virtualIPlclNum, virtualIPValue);
        }

        LIR::Range     range     = LIR::SeqTree(this, setVirtualIP);
        GenTree* const firstNode = range.FirstNode();
        GenTree* const lastNode  = range.LastNode();

        if (beforeNode != nullptr)
        {
            LIR::AsRange(block).InsertBefore(beforeNode, std::move(range));
        }
        else
        {
            LIR::AsRange(block).InsertAtBeginning(std::move(range));
        }

        LIR::ReadOnlyRange blockRange(firstNode, lastNode);
        m_pLowering->LowerRange(block, blockRange);

        updatesAdded++;
    };

    // Elide redundant Virtual IP stores: a store is redundant when the required value is
    // already on the frame on every path into the block.
    //
    struct PerBlockData
    {
        enum : unsigned
        {
            VIP_UNSET = UINT_MAX,     // no value yet (meet identity)
            VIP_MANY  = UINT_MAX - 1, // conflicting or unknown value
        };

        unsigned requiredVip  = 0;         // virtual IP this block requires on the frame
        unsigned funcIndex    = 0;         // owning func index
        unsigned availableIn  = VIP_UNSET; // virtual IP available on entry
        unsigned availableOut = VIP_UNSET; // virtual IP available on exit
        bool     isRequired   = false;     // block needs a correct value on the frame
        bool     isFuncEntry  = false;     // first block of its func
    };

    const unsigned      numBlocks  = fgBBNumMax + 1;
    PerBlockData* const blockData  = new (this, CMK_WasmEH) PerBlockData[numBlocks];
    unsigned            vipFuncIdx = 0;

    for (FuncInfoDsc* const func : Funcs())
    {
        func->startVirtualIP = virtualIP;
        bool vipFirstInFunc  = true;

        if (func->IsMethod())
        {
            // We use Virtual IP as length, and need a value to represent
            // the prolog, so bump by 1 before we get to any EH or GC point.
            //
            virtualIP += 1;
        }

        for (BasicBlock* const block : func->Blocks(this))
        {
            EHblkDsc* const hndDsc = ehGetBlockHndDsc(block);
            EHblkDsc* const tryDsc = ehGetBlockTryDsc(block);

            // Bump the virtual IP each time we enter a new region.
            //
            if ((tryDsc != nullptr) && (block == tryDsc->ebdTryBeg))
            {
                virtualIP++;

                const unsigned tryIndex               = block->getTryIndex();
                const unsigned clauseIndex            = compEHTabOrderToVMClauseOrder[tryIndex];
                clauses[clauseIndex].clause.TryOffset = virtualIP;

                // Multiple try regions can begin at the same block.
                // Update all of their offsets here.
                //
                for (EHblkDsc* const enclosingDsc : EHClauses(this, tryDsc))
                {
                    if (enclosingDsc->ebdTryBeg == block)
                    {
                        // These should be mutual-protect trys.
                        //
                        assert(EHblkDsc::ebdIsSameTry(tryDsc, enclosingDsc));
                        const unsigned enclosingTryIndex    = ehGetIndex(enclosingDsc);
                        const unsigned enclosingClauseIndex = compEHTabOrderToVMClauseOrder[enclosingTryIndex];
                        clauses[enclosingClauseIndex].clause.TryOffset = virtualIP;
                    }
                }
            }

            if ((hndDsc != nullptr) && (block == hndDsc->ebdHndBeg))
            {
                virtualIP++;
                const unsigned hndIndex                   = block->getHndIndex();
                const unsigned clauseIndex                = compEHTabOrderToVMClauseOrder[hndIndex];
                clauses[clauseIndex].clause.HandlerOffset = virtualIP;
            }

            if ((hndDsc != nullptr) && hndDsc->HasFilter() && (block == hndDsc->ebdFilter))
            {
                virtualIP++;
                // For filters we store the offset in the class token field.
                //
                const unsigned filterIndex             = block->getHndIndex();
                const unsigned clauseIndex             = compEHTabOrderToVMClauseOrder[filterIndex];
                clauses[clauseIndex].clause.ClassToken = vipFirstInFunc ? func->startVirtualIP : virtualIP;
            }

            // Record the required Virtual IP and store-site/entry flags for each block.
            //
            PerBlockData& data = blockData[block->bbNum];
            data.requiredVip   = virtualIP;
            data.funcIndex     = vipFuncIdx;
            // Throw helpers inherit the throwing site's Virtual IP.
            data.isRequired =
                !block->HasFlag(BBF_THROW_HELPER) && (!block->isEmpty() || block->KindIs(BBJ_CALLFINALLY));
            if (vipFirstInFunc)
            {
                data.isFuncEntry = true;
                vipFirstInFunc   = false;
            }

            // If this is the end of the region, update its extent.
            // (note TryLength and HandlerLength are actually interpreted as the end offset).
            //
            if ((tryDsc != nullptr) && (block == tryDsc->ebdTryLast))
            {
                virtualIP++;
                const unsigned tryIndex    = block->getTryIndex();
                const unsigned clauseIndex = compEHTabOrderToVMClauseOrder[tryIndex];
                assert(virtualIP > clauses[clauseIndex].clause.TryOffset);
                clauses[clauseIndex].clause.TryLength = virtualIP;

                // Multiple try regions can end at the same block.
                // Update all of their extents here.
                //
                // These do not have to be mutual-protect trys.
                //
                for (EHblkDsc* const enclosingDsc : EHClauses(this, tryDsc))
                {
                    if (enclosingDsc->ebdTryLast == block)
                    {
                        const unsigned enclosingTryIndex    = ehGetIndex(enclosingDsc);
                        const unsigned enclosingClauseIndex = compEHTabOrderToVMClauseOrder[enclosingTryIndex];
                        assert(virtualIP > clauses[enclosingClauseIndex].clause.TryOffset);
                        clauses[enclosingClauseIndex].clause.TryLength = virtualIP;
                    }
                }
            }

            if ((hndDsc != nullptr) && (block == hndDsc->ebdHndLast))
            {
                virtualIP++;
                const unsigned hndIndex    = block->getHndIndex();
                const unsigned clauseIndex = compEHTabOrderToVMClauseOrder[hndIndex];
                assert(virtualIP > clauses[clauseIndex].clause.HandlerOffset);
                clauses[clauseIndex].clause.HandlerLength = virtualIP;
            }

            if ((hndDsc != nullptr) && hndDsc->HasFilter() && (block->Next() == hndDsc->ebdHndBeg))
            {
                // Filter length is implicit
                virtualIP++;
            }
        }

        if (func->IsMethod())
        {
            virtualIP += 1;
        }

        func->endVirtualIP = virtualIP;
        vipFuncIdx++;
    }

    if (!IsNativeAot() && (compHndBBtabCount == 0))
    {
        assert(virtualIP == 2);
        // The only observable virtual IP is 1, so no virtual IP stores are needed.
        //
        // A method that makes no calls does not need a frame header.
        // Only check for this when optimizing, to save throughput.
        //
        bool needsFrameHeader = false;
        for (BasicBlock* const block : Blocks())
        {
            if (blockData[block->bbNum].isRequired)
            {
                needsFrameHeader = true;
                break;
            }
        }

        if (needsFrameHeader && opts.OptimizationEnabled() && !fgWasmMayEmitCall())
        {
            JITDUMP("Method makes no calls; omitting frame header\n");
            needsFrameHeader = false;
        }

        if (needsFrameHeader)
        {
            getVirtualIPLclNum();
        }

        JITDUMP("Virtual IP is always 1; omitting frame stores\n");
        return lvaWasmVirtualIP == BAD_VAR_NUM ? PhaseStatus::MODIFIED_NOTHING : PhaseStatus::MODIFIED_EVERYTHING;
    }

    // Solve the available-Virtual-IP dataflow: a block's incoming value is the meet of its
    // in-func predecessors' outgoing values (cross-func edges and function entries are unknown).
    //
    class VirtualIPMerge
    {
        PerBlockData* const m_data;
        unsigned            m_merge;

        void MeetInto(unsigned value)
        {
            if (value == PerBlockData::VIP_UNSET)
            {
                return;
            }
            if (m_merge == PerBlockData::VIP_UNSET)
            {
                m_merge = value;
            }
            else if ((m_merge == PerBlockData::VIP_MANY) || (value == PerBlockData::VIP_MANY) || (m_merge != value))
            {
                m_merge = PerBlockData::VIP_MANY;
            }
        }

    public:
        VirtualIPMerge(PerBlockData* data)
            : m_data(data)
            , m_merge(PerBlockData::VIP_UNSET)
        {
        }

        void StartMerge(BasicBlock* block)
        {
            m_merge = m_data[block->bbNum].isFuncEntry ? PerBlockData::VIP_MANY : PerBlockData::VIP_UNSET;
        }

        void Merge(BasicBlock* block, BasicBlock* pred, unsigned dupCount)
        {
            const bool crossFunc = m_data[pred->bbNum].funcIndex != m_data[block->bbNum].funcIndex;
            MeetInto(crossFunc ? PerBlockData::VIP_MANY : m_data[pred->bbNum].availableOut);
        }

        void MergeHandler(BasicBlock* block, BasicBlock* tryBeg, BasicBlock* tryLast)
        {
            // Handler funclets have a fresh frame; nothing is available on entry.
            //
            MeetInto(PerBlockData::VIP_MANY);
        }

        bool EndMerge(BasicBlock* block)
        {
            PerBlockData& data = m_data[block->bbNum];
            data.availableIn   = m_merge;
            const unsigned out = data.isRequired ? data.requiredVip : m_merge;
            if (out != data.availableOut)
            {
                data.availableOut = out;
                return true;
            }
            return false;
        }
    };

    VirtualIPMerge vipMerge(blockData);
    DataFlow       vipFlow(this);
    vipFlow.ForwardAnalysis(vipMerge);

    // ForwardAnalysis builds the generic DFS tree; drop it so later wasm phases recompute theirs.
    fgInvalidateDfsTree();

    // Emit a store only where a required block's value is not already available on every path in.
    //
    for (FuncInfoDsc* const func : Funcs())
    {
        for (BasicBlock* const block : func->Blocks(this))
        {
            const PerBlockData& data = blockData[block->bbNum];

            // A required block reached by the dataflow leaves its required value on the frame.
            // Unreachable blocks are never visited, so their availableOut keeps its default.
            //
            assert(!data.isRequired || (data.availableOut == data.requiredVip) ||
                   (data.availableOut == PerBlockData::VIP_UNSET));

            if (data.isRequired && (data.availableIn != data.requiredVip))
            {
                updateVirtualIPOnFrame(func, block, data.requiredVip);
            }
        }
    }

#ifdef DEBUG
    if (compHndBBtabCount > 0)
    {
        // Describe the EH clause info...
        //
        JITDUMP("EH virtual IP ranges\n");
        for (EHblkDsc* const dsc : EHClauses(this))
        {
            const unsigned index       = ehGetIndex(dsc);
            const unsigned clauseIndex = compEHTabOrderToVMClauseOrder[index];

            JITDUMP("EH#%02u: Try [%04u..%04u)", index, clauses[clauseIndex].clause.TryOffset,
                    clauses[clauseIndex].clause.TryLength);

            if (dsc->HasFilter())
            {
                JITDUMP(" Filter [%04u..%04u)\n", clauses[clauseIndex].clause.ClassToken,
                        clauses[clauseIndex].clause.HandlerOffset);
            }

            JITDUMP(" Handler [%04u..%04u)\n", clauses[clauseIndex].clause.HandlerOffset,
                    clauses[clauseIndex].clause.HandlerLength);
        }

        // Verify that funclet Virtual IP ranges are disjoint.
        //
        for (FuncInfoDsc* const func1 : Funcs())
        {
            for (FuncInfoDsc* const func2 : Funcs())
            {
                if (func1 == func2)
                {
                    break;
                }

                assert((func1->endVirtualIP <= func2->startVirtualIP) ||
                       (func2->endVirtualIP <= func1->startVirtualIP));
            }
        }
    }
#endif // DEBUG

    return updatesAdded == 0 ? PhaseStatus::MODIFIED_NOTHING : PhaseStatus::MODIFIED_EVERYTHING;
}
