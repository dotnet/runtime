// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

//
//
//                                    CopyProp
//
// This stage performs value numbering based copy propagation. Since copy propagation
// is about data flow, we cannot find them in assertion prop phase. In assertion prop
// we can identify copies, like so: if (a == b) else, i.e., control flow assertions.
//
// To identify data flow copies, we'll follow a similar approach to SSA renaming.
// We would walk each path in the graph keeping track of every live definition. Thus
// when we see a variable that shares the VN with a live definition, we'd replace this
// variable with the variable in the live definition, if suitable.
//
///////////////////////////////////////////////////////////////////////////////////////

#include "jitpch.h"
#include "ssabuilder.h"
#include "treelifeupdater.h"

//------------------------------------------------------------------------------
// optCopyPropDefVN: get the conservative VN of a live copy prop def
//
// Arguments:
//    def - the live copy prop def
//
// Returns:
//    The VN, or NoVN if the def is not available for copy prop.
//
static ValueNum optCopyPropDefVN(const Compiler::CopyPropSsaDef& def)
{
    LclSsaVarDsc* const ssaDef = def.GetSsaDef();
    return (ssaDef == nullptr) ? ValueNumStore::NoVN : ssaDef->m_vnPair.GetConservative();
}

//------------------------------------------------------------------------------
// optCopyPropIncrementVNCount: note that one more live def has a given VN
//
// Arguments:
//    liveDefVNCounts - map from VN to number of currently live defs with that VN
//    vn              - the VN of the def that became live (may be NoVN)
//
static void optCopyPropIncrementVNCount(Compiler::VNToLiveDefCountMap* liveDefVNCounts, ValueNum vn)
{
    if (vn != ValueNumStore::NoVN)
    {
        (*liveDefVNCounts->LookupPointerOrAdd(vn, 0))++;
    }
}

//------------------------------------------------------------------------------
// optCopyPropDecrementVNCount: note that one fewer live def has a given VN
//
// Arguments:
//    liveDefVNCounts - map from VN to number of currently live defs with that VN
//    vn              - the VN of the def that is no longer live (may be NoVN)
//
static void optCopyPropDecrementVNCount(Compiler::VNToLiveDefCountMap* liveDefVNCounts, ValueNum vn)
{
    if (vn != ValueNumStore::NoVN)
    {
        unsigned* const count = liveDefVNCounts->LookupPointer(vn);
        assert((count != nullptr) && (*count > 0));
        (*count)--;
    }
}

//------------------------------------------------------------------------------
// optBlockCopyPropPopStacks: pop copy prop stack
//
// Arguments:
//    block           - block whose definitions should be popped
//    curSsaName      - map from lclNum to its currently live definitions as a stack
//    liveDefVNCounts - map from VN to the number of currently live definitions with that VN
//
// Notes:
//    Corresponding to the live definition pushes, pop the stack as we finish a sub-paths
//    of the graph originating from the block. Refer SSA renaming for any additional info.
//    "curSsaName" tracks the currently live definitions, and "liveDefVNCounts" tracks
//    how many of those (top of stack) definitions have each VN.
//
void Compiler::optBlockCopyPropPopStacks(BasicBlock*          block,
                                         LclNumToLiveDefsMap* curSsaName,
                                         VNToLiveDefCountMap* liveDefVNCounts)
{
    auto popDef = [=](unsigned defLclNum, unsigned defSsaNum) {
        CopyPropSsaDefStack* stack = nullptr;
        if ((defSsaNum != SsaConfig::RESERVED_SSA_NUM) && curSsaName->Lookup(defLclNum, &stack))
        {
            optCopyPropDecrementVNCount(liveDefVNCounts, optCopyPropDefVN(stack->Pop()));
            if (stack->Empty())
            {
                curSsaName->Remove(defLclNum);
            }
            else
            {
                optCopyPropIncrementVNCount(liveDefVNCounts, optCopyPropDefVN(stack->Top()));
            }
        }
    };

    for (Statement* const stmt : block->Statements())
    {
        for (GenTree* const tree : stmt->TreeList())
        {
            if (!tree->OperIsSsaDef())
            {
                continue;
            }

            auto visitDef = [=](const auto& def) {
                popDef(def.GetLclNum(), def.GetSsaNum(this));
                return GenTree::VisitResult::Continue;
            };

            tree->VisitLogicalLocalDefs(this, visitDef);
        }
    }

    for (SsaPhi* phi : block->bbSsaPhis)
    {
        popDef(phi->LclNum, phi->SsaNum);
    }

    // Pop the handler entry opaque defs pushed for this block.
    if ((m_handlerEntryDefs != nullptr) && block->hasHndIndex())
    {
        ArrayStack<HandlerEntryDef>* defs;
        if (m_handlerEntryDefs->Lookup(block, &defs))
        {
            for (int i = 0; i < defs->Height(); i++)
            {
                const HandlerEntryDef& def = defs->BottomRef(i);
                popDef(def.lclNum, def.ssaNum);
            }
        }
    }
}

#ifdef DEBUG
//------------------------------------------------------------------------------
// optDumpCopyPropStack: dump copy prop stack
//
// Arguments:
//    curSsaName - The map from lclNum to its recently live definitions as a stack
//
void Compiler::optDumpCopyPropStack(LclNumToLiveDefsMap* curSsaName)
{
    JITDUMP("{ ");
    for (LclNumToLiveDefsMap::Node* const iter : LclNumToLiveDefsMap::KeyValueIteration(curSsaName))
    {
        unsigned      defLclNum  = iter->GetKey();
        GenTree*      lclDefNode = iter->GetValue()->Top().GetDefNode();
        LclSsaVarDsc* ssaDef     = iter->GetValue()->Top().GetSsaDef();

        if (ssaDef != nullptr)
        {
            unsigned defSsaNum = lvaGetDesc(defLclNum)->GetSsaNumForSsaDef(ssaDef);
            if (lclDefNode == nullptr)
            {
                JITDUMP("[%s]:V%02u/%u ", ssaDef->GetPhi() == nullptr ? "hndent" : "phi", defLclNum, defSsaNum);
            }
            else
            {
                JITDUMP("[%06d]:V%02u/%u ", dspTreeID(lclDefNode), defLclNum, defSsaNum);
            }
        }
        else
        {
            JITDUMP("[%06d]:V%02u/NA ", dspTreeID(lclDefNode), defLclNum);
        }
    }
    JITDUMP("}\n\n");
}
#endif
//------------------------------------------------------------------------------
// optCopyProp_LclVarScore: compute if the copy prop will be beneficial
//
// Arguments:
//    lclVarDsc  - variable that is target of a potential copy prop
//    copyVarDsc - variable that is source of a potential copy prop
//    preferOp2  - true to favor the copy (source) when otherwise equally profitable
//
// Returns:
//    "score" indicating relative profitability of the copy
//      (non-negative: favorable)
//
int Compiler::optCopyProp_LclVarScore(const LclVarDsc* lclVarDsc, const LclVarDsc* copyVarDsc, bool preferOp2)
{
    int score = 0;

    if (lclVarDsc->lvHasExceptionalUsesHint)
    {
        score += 4;
    }

    if (copyVarDsc->lvHasExceptionalUsesHint)
    {
        score -= 4;
    }

#ifdef TARGET_X86
    // For doubles we also prefer to change parameters into non-parameter local variables
    if (lclVarDsc->lvType == TYP_DOUBLE)
    {
        if (lclVarDsc->lvIsParam)
        {
            score += 2;
        }

        if (copyVarDsc->lvIsParam)
        {
            score -= 2;
        }
    }
#endif

    // Otherwise we prefer to use the op2LclNum
    return score + ((preferOp2) ? 1 : -1);
}

//------------------------------------------------------------------------------
// optCopyProp : Perform copy propagation on a given tree as we walk the graph and if it is a local
//               variable, then look up all currently live definitions and check if any of those
//               definitions share the same value number. If so, then we can make the replacement.
//
// Arguments:
//    block           - BasicBlock containing stmt
//    stmt            - Statement the tree belongs to
//    tree            - The local tree to perform copy propagation on
//    lclNum          - Number of the local "tree" refers to
//    curSsaName      - The map from lclNum to its recently live definitions as a stack
//    liveDefVNCounts - The map from VN to the number of live definitions with that VN
//
// Returns:
//    Whether any changes were made.
//
bool Compiler::optCopyProp(BasicBlock*          block,
                           Statement*           stmt,
                           GenTreeLclVarCommon* tree,
                           unsigned             lclNum,
                           LclNumToLiveDefsMap* curSsaName,
                           VNToLiveDefCountMap* liveDefVNCounts)
{
    assert((tree->gtFlags & GTF_VAR_DEF) == 0);
    assert(tree->GetLclNum() == lclNum);

    bool                madeChanges = false;
    LclVarDsc* const    varDsc      = lvaGetDesc(lclNum);
    LclSsaVarDsc* const varSsaDsc   = varDsc->GetPerSsaData(tree->GetSsaNum());
    ValueNum const      lclDefVN    = varSsaDsc->m_vnPair.GetConservative();
    assert(lclDefVN != ValueNumStore::NoVN);

    // Quickly rule out the common case where no other local has a live def with this VN,
    // so we can avoid scanning all the live defs.
    //
    unsigned numLiveDefsWithVN = 0;
    if (!liveDefVNCounts->Lookup(lclDefVN, &numLiveDefsWithVN) || (numLiveDefsWithVN == 0))
    {
        return false;
    }

    // If there is just one live def with this VN, and it is the current live def
    // of lclNum itself (typically the def reaching this use), then there is no
    // other local we could copy from.
    //
    if (numLiveDefsWithVN == 1)
    {
        CopyPropSsaDefStack* stack = nullptr;
        if (curSsaName->Lookup(lclNum, &stack) && (optCopyPropDefVN(stack->Top()) == lclDefVN))
        {
            return false;
        }
    }

    for (LclNumToLiveDefsMap::Node* const iter : LclNumToLiveDefsMap::KeyValueIteration(curSsaName))
    {
        unsigned newLclNum = iter->GetKey();

        // Nothing to do if same.
        if (lclNum == newLclNum)
        {
            continue;
        }

        CopyPropSsaDef      newLclDef    = iter->GetValue()->Top();
        LclSsaVarDsc* const newLclSsaDef = newLclDef.GetSsaDef();

        // Likewise, nothing to do if the most recent def is not available.
        if (newLclSsaDef == nullptr)
        {
            continue;
        }

        ValueNum newLclDefVN = newLclSsaDef->m_vnPair.GetConservative();
        assert(newLclDefVN != ValueNumStore::NoVN);

        // If VNs don't match, they still can be the same entity, but we currently
        // don't have tools to prove it. So we skip this case.
        if (newLclDefVN != lclDefVN)
        {
            JITDUMP("orig [%06u] copy V%02u/%u VNs differ\n", dspTreeID(tree), newLclNum,
                    lvaGetDesc(newLclNum)->GetSsaNumForSsaDef(newLclSsaDef));
            continue;
        }

        // It may not be profitable to propagate a local if that changes its expected enregister status.
        LclVarDsc* const newLclVarDsc = lvaGetDesc(newLclNum);
        bool enregOld = !varDsc->lvDoNotEnregister && (!varDsc->IsLiveInOutOfHandler() || IsEHVarARegCandidate(varDsc));
        bool enregNew = !newLclVarDsc->lvDoNotEnregister &&
                        (!newLclVarDsc->IsLiveInOutOfHandler() || IsEHVarARegCandidate(newLclVarDsc));
        if (enregOld != enregNew)
        {
            continue;
        }

        // Avoid having to DNER an otherwise enregisterable local
        if (tree->OperIs(GT_LCL_FLD) && !newLclVarDsc->lvDoNotEnregister)
        {
            continue;
        }

        if (varDsc->lvOnlyUsedOnSynchronousPath || newLclVarDsc->lvOnlyUsedOnSynchronousPath)
        {
            // Do not touch these -- it will likely cause us to unnecessarily save state to the continuation.
            continue;
        }

        if (optCopyProp_LclVarScore(varDsc, newLclVarDsc, true) <= 0)
        {
            continue;
        }

        // Check whether the newLclNum is live before being substituted. Otherwise, we could end
        // up in a situation where there must've been a phi node that got pruned because the variable
        // is not live anymore. For example,
        //  if
        //     x0 = 1
        //  else
        //     x1 = 2
        //  print(c) <-- x is not live here. Let's say 'c' shares the value number with "x0."
        //
        // If we simply substituted 'c' with "x0", we would be wrong. Ideally, there would be a phi
        // node x2 = phi(x0, x1) which can then be used to substitute 'c' with. But because of pruning
        // there would be no such phi node. To solve this we'll check if 'x' is live, before replacing
        // 'c' with 'x.'

        // We compute liveness only on tracked variables. And all SSA locals are tracked.
        assert(newLclVarDsc->lvTracked);

        // Because of this dependence on live variable analysis, CopyProp phase is immediately
        // after Liveness, SSA and VN.
        if (!VarSetOps::IsMember(this, compCurLife, newLclVarDsc->lvVarIndex))
        {
            continue;
        }

        var_types newLclType = newLclVarDsc->TypeGet();
        if (!newLclVarDsc->lvNormalizeOnLoad())
        {
            newLclType = genActualType(newLclType);
        }

        var_types oldLclType = tree->OperIs(GT_LCL_VAR) ? tree->TypeGet() : varDsc->TypeGet();
        if (newLclType != oldLclType)
        {
            continue;
        }

#ifdef DEBUG
        if (verbose)
        {
            JITDUMP("VN based copy assertion for ");
            printTreeID(tree);
            printf(" V%02d " FMT_VN " by ", lclNum, lclDefVN);
            if (newLclDef.GetDefNode() != nullptr)
            {
                printTreeID(newLclDef.GetDefNode());
            }
            printf(" V%02d " FMT_VN ".\n", newLclNum, newLclDefVN);
            DISPNODE(tree);
        }
#endif

        unsigned newSsaNum = newLclVarDsc->GetSsaNumForSsaDef(newLclSsaDef);
        assert(newSsaNum != SsaConfig::RESERVED_SSA_NUM);

        tree->AsLclVarCommon()->SetLclNum(newLclNum);
        tree->AsLclVarCommon()->SetSsaNum(newSsaNum);
        if (newLclVarDsc->RequiresGlobRefFlag())
        {
            tree->gtFlags |= GTF_GLOB_REF;
        }

        // Update VN to match, and propagate up through any enclosing commas.
        // (we could in principle try updating through other parents, but
        // we lack VN's context for memory, so can't get them all).
        //
        if (newLclDefVN != lclDefVN)
        {
            tree->SetVNs(newLclSsaDef->m_vnPair);
            GenTree* parent = tree->gtGetParent(nullptr);

            while ((parent != nullptr) && parent->OperIs(GT_COMMA))
            {
                JITDUMP(" Updating COMMA parent VN [%06u]\n", dspTreeID(parent));
                ValueNumPair op1Xvnp = vnStore->VNPExceptionSet(parent->AsOp()->gtOp1->gtVNPair);
                parent->SetVNs(vnStore->VNPWithExc(parent->AsOp()->gtOp2->gtVNPair, op1Xvnp));
                parent = parent->gtGetParent(nullptr);
            }
        }
        gtUpdateSideEffects(stmt, tree);
        newLclSsaDef->AddUse(block);

#ifdef DEBUG
        if (verbose)
        {
            printf("copy propagated to:\n");
            DISPNODE(tree);
        }
#endif

        madeChanges = true;
        break;
    }

    return madeChanges;
}

//------------------------------------------------------------------------------
// optCopyPropPushDef: Push the new live SSA def on the stack.
//
// Arguments:
//    lclNode         - The local tree representing "the def"
//    lclNum          - The logical local being defined
//    ssaNum          - The SSA number of the definition
//    curSsaName      - The map of local numbers to stacks of their defs
//    liveDefVNCounts - The map from VN to the number of live definitions with that VN
//
void Compiler::optCopyPropPushDef(GenTree*             lclNode,
                                  unsigned             lclNum,
                                  unsigned             ssaNum,
                                  LclNumToLiveDefsMap* curSsaName,
                                  VNToLiveDefCountMap* liveDefVNCounts)
{
    // Shadowed parameters are special: they will (at most) have one use, as values in a store
    // to their shadow, and we must not substitute them anywhere. So we'll not push any defs.
    if ((gsShadowVarInfo != nullptr) && lvaGetDesc(lclNum)->lvIsParam &&
        (gsShadowVarInfo[lclNum].shadowCopy != BAD_VAR_NUM))
    {
        assert(!curSsaName->Lookup(lclNum));
        return;
    }

    if (ssaNum == SsaConfig::RESERVED_SSA_NUM)
    {
        return;
    }

    LclSsaVarDsc* ssaDef = lvaGetDesc(lclNum)->GetPerSsaData(ssaNum);

    CopyPropSsaDefStack* defStack;
    if (!curSsaName->Lookup(lclNum, &defStack))
    {
        defStack = new (curSsaName->GetAllocator()) CopyPropSsaDefStack(curSsaName->GetAllocator());
        curSsaName->Set(lclNum, defStack);
    }
    else
    {
        // The current top def for this local is about to become shadowed.
        optCopyPropDecrementVNCount(liveDefVNCounts, optCopyPropDefVN(defStack->Top()));
    }

    defStack->Push(CopyPropSsaDef(ssaDef, lclNode));
    optCopyPropIncrementVNCount(liveDefVNCounts, optCopyPropDefVN(defStack->Top()));
}

//------------------------------------------------------------------------------
// optBlockCopyProp : Perform copy propagation using currently live definitions on the current block's
//                    variables. Also as new definitions are encountered update the "curSsaName" which
//                    tracks the currently live definitions.
//
// Arguments:
//    block           - Block to process
//    curSsaName      - The map from lclNum to its recently live definitions as a stack
//    liveDefVNCounts - The map from VN to the number of live definitions with that VN
//
// Returns:
//    true if any copy prop was done
//
bool Compiler::optBlockCopyProp(BasicBlock*          block,
                                LclNumToLiveDefsMap* curSsaName,
                                VNToLiveDefCountMap* liveDefVNCounts)
{
#ifdef DEBUG
    JITDUMP("Copy Assertion for " FMT_BB "\n", block->bbNum);
    if (verbose)
    {
        printf("  curSsaName stack: ");
        optDumpCopyPropStack(curSsaName);
    }
#endif

    // We are not generating code so we don't need to deal with liveness change
    TreeLifeUpdater<false> treeLifeUpdater(this);
    bool                   madeChanges = false;

    // Handler entry opaque defs must shadow outer definitions here just as the handler
    // phi defs they replace did, in sync with the SSA renaming process.
    if ((m_handlerEntryDefs != nullptr) && block->hasHndIndex())
    {
        ArrayStack<HandlerEntryDef>* defs;
        if (m_handlerEntryDefs->Lookup(block, &defs))
        {
            for (int i = 0; i < defs->Height(); i++)
            {
                const HandlerEntryDef& def = defs->BottomRef(i);
                optCopyPropPushDef(nullptr, def.lclNum, def.ssaNum, curSsaName, liveDefVNCounts);
            }
        }
    }

    // Phi definitions precede the executable statements.
    for (SsaPhi* phi : block->bbSsaPhis)
    {
        optCopyPropPushDef(nullptr, phi->LclNum, phi->SsaNum, curSsaName, liveDefVNCounts);
    }

    compCurLifeTree = nullptr;
    VarSetOps::Assign(this, compCurLife, block->bbLiveIn);
    for (Statement* const stmt : block->Statements())
    {
        // Walk the tree to find if any local variable can be replaced with current live definitions.
        // Simultaneously, push live definitions on the stack - that logic must be in sync with the
        // SSA renaming process.
        for (GenTree* const tree : stmt->TreeList())
        {
            treeLifeUpdater.UpdateLife<false>(tree);

            if (tree->OperIsSsaDef())
            {
                auto visitDef = [=](const auto& def) {
                    optCopyPropPushDef(def.GetDefNode(), def.GetLclNum(), def.GetSsaNum(this), curSsaName,
                                       liveDefVNCounts);
                    return GenTree::VisitResult::Continue;
                };

                tree->VisitLogicalLocalDefs(this, visitDef);
            }
            else if (tree->OperIs(GT_LCL_VAR, GT_LCL_FLD) && tree->AsLclVarCommon()->HasSsaName())
            {
                unsigned lclNum = tree->AsLclVarCommon()->GetLclNum();

                // Seed the stack with the implicit entry definition of a parameter.
                if (lvaGetDesc(lclNum)->lvIsParam && !curSsaName->Lookup(lclNum))
                {
                    optCopyPropPushDef(tree->AsLclVarCommon(), lclNum, tree->AsLclVarCommon()->GetSsaNum(), curSsaName,
                                       liveDefVNCounts);
                }

                // TODO-Review: EH successor/predecessor iteration seems broken.
                if (block->CatchTypeIs(BBCT_FINALLY, BBCT_FAULT))
                {
                    continue;
                }

                madeChanges |= optCopyProp(block, stmt, tree->AsLclVarCommon(), lclNum, curSsaName, liveDefVNCounts);
            }
        }
    }

    return madeChanges;
}

//------------------------------------------------------------------------------
// optVnCopyProp: value numbering based copy propagation
//
// Returns:
//    Suitable phase status
//
// Notes:
//
//   This phase performs value numbering based copy propagation. Since copy propagation
//   is about data flow, we cannot find them in assertion prop phase. In assertion prop
//   we can identify copies that like so: if (a == b) else, i.e., control flow assertions.
//
//   To identify data flow copies, we follow a similar approach to SSA renaming. We walk
//   each path in the graph keeping track of every live definition. Thus when we see a
//   variable that shares the VN with a live definition, we'd replace this variable with
//   the variable in the live definition.
//
//   We do this to be in conventional SSA form. This can very well be changed later.
//
//   For example, on some path in the graph:
//      a0 = x0
//      :            <- other blocks
//      :
//      a1 = y0
//      :
//      :            <- other blocks
//      b0 = x0, we cannot substitute x0 with a0, because currently our backend doesn't
//   treat lclNum and ssaNum together as a variable, but just looks at lclNum. If we
//   substituted x0 with a0, then we'd be in general SSA form.
//
PhaseStatus Compiler::optVnCopyProp()
{
    if (fgSsaPassesCompleted == 0)
    {
        return PhaseStatus::MODIFIED_NOTHING;
    }

    // Copy prop can only replace a use of one local with another local that has a
    // live def with the same VN. The replacement def must be one copy prop pushes:
    // any def in the IR, or the entry def of a param or "this". The use can come
    // from any SSA def, including implicit entry defs of other locals (e.g.
    // zero-init locals, which all share the VN of a typed zero constant).
    //
    // So, if no VN has defs from two different locals with at least one of those
    // defs a possible replacement, there is nothing to do.
    //
    bool foundCopyCandidate = false;
    {
        struct VNDefInfo
        {
            unsigned lclNum;
            bool     hasMultipleLcls;
            bool     hasCandidate;
        };

        typedef JitHashTable<ValueNum, JitSmallPrimitiveKeyFuncs<ValueNum>, VNDefInfo> VNToDefInfoMap;
        VNToDefInfoMap vnToDefInfo(getAllocator(CMK_CopyProp));

        for (unsigned lclNum = 0; (lclNum < lvaCount) && !foundCopyCandidate; lclNum++)
        {
            if (!lvaInSsa(lclNum))
            {
                continue;
            }

            LclVarDsc* const varDsc        = lvaGetDesc(lclNum);
            bool const       isParamOrThis = varDsc->lvIsParam || (lclNum == info.compThisArg);

            // Same condition SSA and VN use to decide if the local has an implicit
            // entry def (which, if present, is the def at FIRST_SSA_NUM).
            bool const hasEntryDef = isParamOrThis || info.compInitMem || varDsc->lvMustInit ||
                                     (varTypeIsGC(varDsc) && !varDsc->lvHasExplicitInit) ||
                                     VarSetOps::IsMember(this, fgFirstBB->bbLiveIn, varDsc->lvVarIndex);

            for (unsigned i = 0; i < varDsc->lvPerSsaData.GetCount(); i++)
            {
                LclSsaVarDsc* const ssaDef = varDsc->lvPerSsaData.GetSsaDefByIndex(i);
                ValueNum const      vn     = ssaDef->m_vnPair.GetConservative();
                if (vn == ValueNumStore::NoVN)
                {
                    continue;
                }

                // Index 0 is FIRST_SSA_NUM. Only params and "this" have their
                // entry defs pushed as candidates.
                bool const isEntryDef  = (i == 0) && hasEntryDef;
                bool const isCandidate = !isEntryDef || isParamOrThis;
                VNDefInfo* defInfo     = vnToDefInfo.LookupPointer(vn);

                if (defInfo == nullptr)
                {
                    vnToDefInfo.Set(vn, {lclNum, false, isCandidate});
                    continue;
                }

                defInfo->hasMultipleLcls |= (defInfo->lclNum != lclNum);
                defInfo->hasCandidate |= isCandidate;

                if (defInfo->hasMultipleLcls && defInfo->hasCandidate)
                {
                    foundCopyCandidate = true;
                    break;
                }
            }
        }

        if (!foundCopyCandidate)
        {
            JITDUMP("No VN is shared by a candidate def and a def of another local, nothing to copy prop\n");
#ifndef DEBUG
            return PhaseStatus::MODIFIED_NOTHING;
#endif
        }
    }

    VarSetOps::AssignNoCopy(this, compCurLife, VarSetOps::MakeEmpty(this));

    class CopyPropDomTreeVisitor : public DomTreeVisitor<CopyPropDomTreeVisitor>
    {
        // The map from lclNum to its recently live definitions as a stack.
        LclNumToLiveDefsMap m_curSsaName;
        // The number of currently live definitions with a given VN.
        VNToLiveDefCountMap m_liveDefVNCounts;
        bool                m_madeChanges = false;

    public:
        CopyPropDomTreeVisitor(Compiler* compiler)
            : DomTreeVisitor(compiler)
            , m_curSsaName(compiler->getAllocator(CMK_CopyProp))
            , m_liveDefVNCounts(compiler->getAllocator(CMK_CopyProp))
            , m_madeChanges(false)
        {
        }

        bool MadeChanges() const
        {
            return m_madeChanges;
        }

        void PreOrderVisit(BasicBlock* block)
        {
            // TODO-Cleanup: Move this function from Compiler to this class.
            m_madeChanges |= m_compiler->optBlockCopyProp(block, &m_curSsaName, &m_liveDefVNCounts);
        }

        void PostOrderVisit(BasicBlock* block)
        {
            // TODO-Cleanup: Move this function from Compiler to this class.
            m_compiler->optBlockCopyPropPopStacks(block, &m_curSsaName, &m_liveDefVNCounts);
        }

        void PropagateCopies()
        {
            WalkTree(m_compiler->m_domTree);

#ifdef DEBUG
            // Verify the definitions remaining are only those we pushed for parameters.
            for (LclNumToLiveDefsMap::Node* const iter : LclNumToLiveDefsMap::KeyValueIteration(&m_curSsaName))
            {
                unsigned lclNum = iter->GetKey();
                assert(m_compiler->lvaGetDesc(lclNum)->lvIsParam);

                CopyPropSsaDefStack* defStack = iter->GetValue();
                assert(defStack->Height() == 1);
            }
#endif // DEBUG
        }
    };

    CopyPropDomTreeVisitor visitor(this);
    visitor.PropagateCopies();

    // The pre-scan above must never skip a method copy prop would change.
    assert(foundCopyCandidate || !visitor.MadeChanges());

    // Tracked variable count increases after CopyProp, so don't keep a shorter array around.
    // Destroy (release) the varset.
    VarSetOps::AssignNoCopy(this, compCurLife, VarSetOps::UninitVal());

    return visitor.MadeChanges() ? PhaseStatus::MODIFIED_EVERYTHING : PhaseStatus::MODIFIED_NOTHING;
}
