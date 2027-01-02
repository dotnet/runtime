// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "jitpch.h"

#ifdef _MSC_VER
#pragma hdrstop
#endif

#include "fgprofilesynthesis.h"

//------------------------------------------------------------------------
// AdjustThrowEdgeLikelihoods: Find throw blocks in the flowgraph, and propagate
// their throwable state through their predecessors in postorder.
// Then, adjust heuristic-based likelihoods of edges into paths known to throw.
//
// Arguments:
//   compiler - the Compiler object
//
// Returns:
//   Suitable phase status
//
// static
PhaseStatus ProfileSynthesis::AdjustThrowEdgeLikelihoods(Compiler* compiler)
{
    const FlowGraphDfsTree* dfsTree = compiler->m_dfsTree;
    assert(dfsTree != nullptr);
    BitVecTraits traits = dfsTree->PostOrderTraits();
    BitVec       willThrow(BitVecOps::MakeEmpty(&traits));

    // Adjusts the likelihoods out of a block that conditionally flows into a path that throws
    auto tweakLikelihoods = [&](BasicBlock* block) {
        assert(block->KindIs(BBJ_COND));
        FlowEdge *throwEdge, *normalEdge;

        if (BitVecOps::IsMember(&traits, willThrow, block->GetTrueTarget()->bbPostorderNum))
        {
            throwEdge  = block->GetTrueEdge();
            normalEdge = block->GetFalseEdge();
        }
        else
        {
            throwEdge  = block->GetFalseEdge();
            normalEdge = block->GetTrueEdge();
        }

        throwEdge->setLikelihood(throwLikelihood);
        normalEdge->setLikelihood(1.0 - throwLikelihood);
    };

    bool modified = false;

    // Walk the flowgraph in postorder, propagating throw state backwards
    for (unsigned i = 0; i < dfsTree->GetPostOrderCount(); i++)
    {
        BasicBlock* const block = dfsTree->GetPostOrder(i);
        if (block->KindIs(BBJ_THROW))
        {
            JITDUMP(FMT_BB " will throw.\n", block->bbNum);
            BitVecOps::AddElemD(&traits, willThrow, i);
        }
        // Avoid slightly more expensive successor iteration for blocks with one outgoing edge
        else if ((block->GetUniqueSucc() != nullptr) &&
                 BitVecOps::IsMember(&traits, willThrow, block->GetUniqueSucc()->bbPostorderNum))
        {
            JITDUMP(FMT_BB " flows into a throw block.\n", block->bbNum);
            BitVecOps::AddElemD(&traits, willThrow, i);
        }
        else
        {
            bool anyPathThrows = false;
            bool allPathsThrow = true;

            for (BasicBlock* const succBlock : block->Succs())
            {
                if (BitVecOps::IsMember(&traits, willThrow, succBlock->bbPostorderNum))
                {
                    anyPathThrows = true;
                }
                else
                {
                    allPathsThrow = false;
                }
            }

            if (anyPathThrows)
            {
                if (allPathsThrow)
                {
                    JITDUMP(FMT_BB " flows into a throw block.\n", block->bbNum);
                    BitVecOps::AddElemD(&traits, willThrow, i);
                }
                else if (block->KindIs(BBJ_COND) && block->GetTrueEdge()->isHeuristicBased())
                {
                    JITDUMP(FMT_BB " can flow into a throw block.\n", block->bbNum);
                    assert(block->GetFalseEdge()->isHeuristicBased());
                    tweakLikelihoods(block);
                    modified = true;
                }
            }
        }
    }

    if (modified && compiler->fgIsUsingProfileWeights())
    {
        JITDUMP("Modified edge likelihoods. Data %s inconsistent.\n",
                compiler->fgPgoConsistent ? "is now" : "was already");
        compiler->fgPgoConsistent = false;
    }

    return modified ? PhaseStatus::MODIFIED_EVERYTHING : PhaseStatus::MODIFIED_NOTHING;
}

// TODO
//
// * vet against some real data
// * IR based heuristics (perhaps)
// * During Cp, avoid repeatedly propagating through nested loops
// * Stop the upweight/downweight of loops in rest of jit
// * Durable edge properties (exit, back)
// * Tweak RunRarely to be at or near zero
// * OSR entry weight
// * Special handling for deep nests?
// * Plan for irreducible cases -- MoveNext's

//------------------------------------------------------------------------
// fgProfileSynthesis: update edge likelihoods and block counts based
//   on various strategies
//
// Arguments:
//   options - options to control synthesis
//
void ProfileSynthesis::Run(ProfileSynthesisOption option)
{
    // Retain or compute edge likelihood information
    //
    switch (option)
    {
        case ProfileSynthesisOption::AssignLikelihoods:
            AssignLikelihoods();
            break;

        case ProfileSynthesisOption::RetainLikelihoods:
            break;

        case ProfileSynthesisOption::BlendLikelihoods:
            BlendLikelihoods();
            break;

        case ProfileSynthesisOption::ResetAndSynthesize:
            ClearLikelihoods();
            AssignLikelihoods();
            break;

        case ProfileSynthesisOption::RepairLikelihoods:
            RepairLikelihoods();
            break;

        default:
            assert(!"unexpected profile synthesis option");
            break;
    }

    // Save entry block's weight.
    // If the entry block is a loop header, its weight will be overwritten by ComputeCyclicProbabilities.
    //
    weight_t entryBlockWeight = m_entryBlock->bbWeight;

    // When repairing measured data, loops that need capping are capped at their
    // measured iteration counts, and retries do not blend in heuristic likelihoods
    // (unless there are improper loops).
    //
    bool const repairMeasured =
        (option == ProfileSynthesisOption::RepairLikelihoods) && (JitConfig.JitSynthesisRepairMeasured() != 0);

    if (repairMeasured)
    {
        ComputeMeasuredLoopCaps();
    }

    // When re-solving with likelihoods that came from measured data, those likelihoods
    // already reflect the measured loop iteration counts, so only cap extreme cases.
    //
    if ((option == ProfileSynthesisOption::RetainLikelihoods) && m_comp->fgPgoMeasuredLikelihoods)
    {
        m_cappedLikelihood = maxRepairCap;
    }

    // Determine cyclic probabilities
    //
    ComputeCyclicProbabilities();

    // Assign weights to entry points in the flow graph
    //
    AssignInputWeights(entryBlockWeight);

    // Compute the block weights given the inputs and edge likelihoods
    //
    ComputeBlockWeights();

    // If the initial pass results were approximate, iterate until we get
    // something that is self-consistent (or, accept the fact that
    // the results can never be self-consistent -- infinite loops, eg).
    //
    // Each iteration will blend in increasing amounts of synthetic profile,
    // and also modulate the synthetic probabilities towards 50/50. The net result
    // is that the profile moves towards something "blander" with less dramatic loop
    // iteration counts. This blending helps facilitate convergence, which is also
    // impacted by extremely high loop iteration counts.
    //
    // Put another way, we take an initially approximate profile as a sign that the
    // profile data itself may be a bit suspect, and so we adjust based on a "prior"
    // belief that the profile should be somewhat flatter.
    //
    // When repairing measured data without improper loops, the usual source of
    // approximation is capping, which also adjusted the loop exit likelihoods. So
    // we just recompute weights using those, without blending. But if a capped loop's
    // exits could not be adjusted, or the solver failed to converge, a plain re-solve
    // won't help, so blend.
    //
    bool const blend   = !repairMeasured || (m_improperLoopHeaders > 0);
    unsigned   retries = 0;
    while ((option != ProfileSynthesisOption::RetainLikelihoods) && m_approximate && (retries < maxRepairRetries))
    {
        bool const blendThisRetry = blend || m_unadjustedCappedLoops || (m_cappedCyclicProbabilities == 0);

        JITDUMP("\n\n[%d] Retrying reconstruction with blend factor " FMT_WT ", because %s\n", retries,
                blendThisRetry ? m_blendFactor : 0.0,
                m_cappedCyclicProbabilities ? "capped cyclic probabilities" : "solver failed to converge");

        // Reset
        //
        m_isRetry                   = true;
        m_approximate               = false;
        m_overflow                  = false;
        m_unadjustedCappedLoops     = false;
        m_cappedCyclicProbabilities = 0;
        entryBlockWeight            = m_entryBlock->bbWeight;

        // Regularize the edge likelihoods...
        //
        if (blendThisRetry)
        {
            BlendLikelihoods();
        }

        ComputeCyclicProbabilities();
        AssignInputWeights(entryBlockWeight);
        ComputeBlockWeights();

        // Increase blend factor and decrease synthetic loop likelihoods
        // to try and force convergence (if we blended)
        //
        if (blendThisRetry)
        {
            m_blendFactor = min(1.0, blendFactorGrowthRate * m_blendFactor);
            m_loopExitLikelihood *= 0.9;
            m_loopBackLikelihood *= 0.9;
            m_returnLikelihood *= 1.05;
        }

        retries++;
    }

    // Update pgo info
    //
    const bool             hadPgoWeights = m_comp->fgPgoHaveWeights;
    ICorJitInfo::PgoSource newSource     = ICorJitInfo::PgoSource::Synthesis;

    if (option == ProfileSynthesisOption::RepairLikelihoods)
    {
        newSource = m_comp->fgPgoSource;
    }
    else if (hadPgoWeights && (option == ProfileSynthesisOption::BlendLikelihoods))
    {
        newSource = ICorJitInfo::PgoSource::Blend;
    }

    m_comp->fgPgoHaveWeights = true;
    m_comp->fgPgoSource      = newSource;
    m_comp->fgPgoSynthesized = true;
    m_comp->fgPgoConsistent  = !m_approximate;

    // Track whether the likelihoods (still) reflect measured data, for use by later re-solves.
    //
    if (option != ProfileSynthesisOption::RetainLikelihoods)
    {
        m_comp->fgPgoMeasuredLikelihoods = repairMeasured && HasMeasuredLikelihoods();
    }

    // We don't normally instrument single-edge methods, so treat their synthetic profiles as trusted.
    // For roots, require observed hotness or an explicit speed preference to avoid over-inlining.
    const bool preferSize   = m_comp->opts.jitFlags->IsSet(JitFlags::JIT_FLAG_SIZE_OPT);
    const bool isCctor      = (m_comp->info.compFlags & FLG_CCTOR) == FLG_CCTOR;
    const bool eligibleRoot = ((m_comp->info.compFlags & CORINFO_FLG_AGGRESSIVE_OPT) != 0) ||
                              m_comp->opts.jitFlags->IsSet(JitFlags::JIT_FLAG_SPEED_OPT) ||
                              m_comp->opts.jitFlags->IsSet(JitFlags::JIT_FLAG_TIER1);
    m_comp->fgPgoSingleEdge =
        !isCctor && !preferSize && (m_comp->compIsForInlining() || eligibleRoot) && (m_comp->opts.callInstrCount < 10);

    if (m_comp->fgPgoSingleEdge)
    {
        for (BasicBlock* const block : m_comp->Blocks())
        {
            if (block->NumSucc() > 1)
            {
                m_comp->fgPgoSingleEdge = false;
                break;
            }
        }
    }

    m_comp->Metrics.ProfileSynthesizedBlendedOrRepaired++;

    if (m_approximate)
    {
        JITDUMP("Profile is inconsistent. Bypassing post-phase consistency checks.\n");
        if (!m_comp->fgImportDone)
        {
            m_comp->Metrics.ProfileInconsistentInitially++;
        }
    }

    // Derive the method's call count from the entry block's weight
    //
    if (m_comp->fgIsUsingProfileWeights() && !m_comp->compIsForInlining())
    {
        weight_t entryWeight = m_entryBlock->bbWeight;
        for (FlowEdge* const predEdge : m_entryBlock->PredEdges())
        {
            entryWeight -= predEdge->getLikelyWeight();
        }

        m_comp->fgCalledCount = max(BB_ZERO_WEIGHT, entryWeight);
        JITDUMP("fgCalledCount is " FMT_WT "\n", m_comp->fgCalledCount);
    }

#ifdef DEBUG
    // We want to assert that the profile is consistent.
    // However, we need to defer asserting since invalid IL can
    // match the one-pass convergence criteria (where we assume
    // convergence) but not actually converge because of
    // nonsensical flow.
    //
    // This generally only happens under pure synthesis, because
    // methods with invalid IL won't have real PGO data.
    //
    // Assume all is well.
    //
    m_comp->fgPgoDeferredInconsistency = false;

    if (m_comp->fgPgoConsistent)
    {
        const bool isConsistent =
            m_comp->fgDebugCheckProfileWeights(ProfileChecks::CHECK_LIKELY | ProfileChecks::CHECK_ALL_BLOCKS);

        // We thought profile data was consistent, but it wasn't.
        // Leave a note so we can bypass the post-phase check, and
        // instead assert at the end of fgImport, if we make it that far.
        //
        if (!isConsistent && !m_comp->fgImportDone)
        {
            m_comp->fgPgoDeferredInconsistency = true;
            JITDUMP("Will defer asserting until after importation\n");
        }
    }
#endif
}

//------------------------------------------------------------------------
// AssignLikelihoods: update edge likelihoods and block counts based
//   entirely on heuristics.
//
// Notes:
//   any existing likelihoods are removed in favor of heuristic
//   likelihoods
//
void ProfileSynthesis::AssignLikelihoods()
{
    JITDUMP("Assigning edge likelihoods based on heuristics\n");

    for (BasicBlock* const block : m_comp->Blocks())
    {
        switch (block->GetKind())
        {
            case BBJ_THROW:
            case BBJ_RETURN:
            case BBJ_EHFINALLYRET:
            case BBJ_EHFAULTRET:
                // No successor cases
                // (todo: finally ret may have succs)
                break;

            case BBJ_CALLFINALLY:
            case BBJ_ALWAYS:
            case BBJ_CALLFINALLYRET:
            case BBJ_LEAVE:
            case BBJ_EHCATCHRET:
            case BBJ_EHFILTERRET:
                // Single successor jump cases
                AssignLikelihoodJump(block);
                break;

            case BBJ_COND:
                // Two successor cases
                block->GetTrueEdge()->setHeuristicBased(true);
                block->GetFalseEdge()->setHeuristicBased(true);
                AssignLikelihoodCond(block);
                break;

            case BBJ_SWITCH:
                // N successor cases
                AssignLikelihoodSwitch(block);
                break;

            default:
                unreached();
        }
    }
}

//------------------------------------------------------------------------
// AssignLikelihoodJump: update edge likelihood for a block that always
//   transfers control to its target block
//
// Arguments:
//   block -- block in question
//
void ProfileSynthesis::AssignLikelihoodJump(BasicBlock* block)
{
    FlowEdge* const edge = block->GetTargetEdge();
    edge->setLikelihood(1.0);
}

//------------------------------------------------------------------------
// AssignLikelihoodCond: update edge likelihood for a block that
//   ends in a conditional branch
//
// Arguments:
//   block -- block in question (BBJ_COND)
//
void ProfileSynthesis::AssignLikelihoodCond(BasicBlock* block)
{
    FlowEdge* const trueEdge  = block->GetTrueEdge();
    FlowEdge* const falseEdge = block->GetFalseEdge();

    // Watch for degenerate case
    //
    if (trueEdge == falseEdge)
    {
        assert(trueEdge->getDupCount() == 2);
        trueEdge->setLikelihood(1.0);
        return;
    }

    BasicBlock* const trueTarget  = trueEdge->getDestinationBlock();
    BasicBlock* const falseTarget = falseEdge->getDestinationBlock();

    // THROW heuristic
    //
    bool const isTrueThrow  = trueTarget->KindIs(BBJ_THROW);
    bool const isFalseThrow = falseTarget->KindIs(BBJ_THROW);

    if (isTrueThrow != isFalseThrow)
    {
        if (isTrueThrow)
        {
            trueEdge->setLikelihood(throwLikelihood);
            falseEdge->setLikelihood(1.0 - throwLikelihood);
        }
        else
        {
            trueEdge->setLikelihood(1.0 - throwLikelihood);
            falseEdge->setLikelihood(throwLikelihood);
        }

        return;
    }

    // LOOP BACK EDGE heuristic
    //
    bool const isTrueEdgeBackEdge  = m_loops->IsLoopBackEdge(trueEdge);
    bool const isFalseEdgeBackEdge = m_loops->IsLoopBackEdge(falseEdge);

    if (isTrueEdgeBackEdge != isFalseEdgeBackEdge)
    {
        if (isTrueEdgeBackEdge)
        {
            JITDUMP(FMT_BB "->" FMT_BB " is loop back edge\n", block->bbNum, trueTarget->bbNum);
            trueEdge->setLikelihood(m_loopBackLikelihood);
            falseEdge->setLikelihood(1.0 - m_loopBackLikelihood);
        }
        else
        {
            JITDUMP(FMT_BB "->" FMT_BB " is loop back edge\n", block->bbNum, falseTarget->bbNum);
            trueEdge->setLikelihood(1.0 - m_loopBackLikelihood);
            falseEdge->setLikelihood(m_loopBackLikelihood);
        }

        return;
    }

    // LOOP EXIT EDGE heuristic
    //
    // Consider: adjust probability if loop has multiple exit edges, so that
    // overall exit probability is around 0.1.
    //
    bool const isTrueEdgeExitEdge  = m_loops->IsLoopExitEdge(trueEdge);
    bool const isFalseEdgeExitEdge = m_loops->IsLoopExitEdge(falseEdge);

    if (isTrueEdgeExitEdge != isFalseEdgeExitEdge)
    {
        if (isTrueEdgeExitEdge)
        {
            JITDUMP(FMT_BB "->" FMT_BB " is loop exit edge\n", block->bbNum, trueTarget->bbNum);
            trueEdge->setLikelihood(1.0 - m_loopExitLikelihood);
            falseEdge->setLikelihood(m_loopExitLikelihood);
        }
        else
        {
            JITDUMP(FMT_BB "->" FMT_BB " is loop exit edge\n", block->bbNum, falseTarget->bbNum);
            trueEdge->setLikelihood(m_loopExitLikelihood);
            falseEdge->setLikelihood(1.0 - m_loopExitLikelihood);
        }

        return;
    }

    // RETURN heuristic
    //
    bool const isJumpReturn = trueTarget->KindIs(BBJ_RETURN);
    bool const isNextReturn = falseTarget->KindIs(BBJ_RETURN);

    if (isJumpReturn != isNextReturn)
    {
        if (isJumpReturn)
        {
            trueEdge->setLikelihood(m_returnLikelihood);
            falseEdge->setLikelihood(1.0 - m_returnLikelihood);
        }
        else
        {
            trueEdge->setLikelihood(1.0 - m_returnLikelihood);
            falseEdge->setLikelihood(m_returnLikelihood);
        }

        return;
    }

    // IL OFFSET heuristic
    //
    // Give slight preference to bbNext
    //
    trueEdge->setLikelihood(1.0 - ilNextLikelihood);
    falseEdge->setLikelihood(ilNextLikelihood);
}

//------------------------------------------------------------------------
// AssignLikelihoodSwitch: update edge likelihood for a block that
//   ends in a switch
//
// Arguments:
//   block -- block in question (BBJ_SWITCH)
//
void ProfileSynthesis::AssignLikelihoodSwitch(BasicBlock* block)
{
    // Assume each switch case is equally probable
    //
    const unsigned n = block->GetSwitchTargets()->GetCaseCount();
    assert(n != 0);

    // Check for divide by zero to avoid compiler warnings for Release builds (above assert is removed)
    const weight_t p = (n != 0) ? (1 / (weight_t)n) : 0;

    // Each unique edge gets some multiple of that basic probability
    //
    for (FlowEdge* const succEdge : block->SuccEdges())
    {
        succEdge->setLikelihood(p * succEdge->getDupCount());
    }
}

//------------------------------------------------------------------------
// SumOutgoingLikelihoods: sum existing likelihoods for exiting a block
//
// Arguments:
//   block -- block in question
//   likelihoods -- [optional, out] vector to fill in with the outgoing likelihoods
//
// Returns:
//   Sum of likelihoods of each successor
//
weight_t ProfileSynthesis::SumOutgoingLikelihoods(BasicBlock* block, WeightVector* likelihoods)
{
    weight_t sum = 0;

    if (likelihoods != nullptr)
    {
        likelihoods->clear();
    }

    for (FlowEdge* const succEdge : block->SuccEdges())
    {
        weight_t likelihood = succEdge->getLikelihood();
        if (likelihoods != nullptr)
        {
            likelihoods->push_back(likelihood);
        }
        sum += likelihood;
    }

    return sum;
}

//------------------------------------------------------------------------
// RepairLikelihoods: find nodes with inconsistent or missing likelihoods
//   and update them with heuristics.
//
// Notes:
//   Existing likelihoods are retained, if consistent.
//
void ProfileSynthesis::RepairLikelihoods()
{
    JITDUMP("Repairing inconsistent or missing edge likelihoods\n");

    for (BasicBlock* const block : m_comp->Blocks())
    {
        switch (block->GetKind())
        {
            case BBJ_THROW:
            case BBJ_RETURN:
            case BBJ_EHFINALLYRET:
            case BBJ_EHFAULTRET:
                // No successor cases
                // Nothing to do.
                break;

            case BBJ_CALLFINALLY:
            case BBJ_ALWAYS:
            case BBJ_CALLFINALLYRET:
            case BBJ_LEAVE:
            case BBJ_EHCATCHRET:
            case BBJ_EHFILTERRET:
                // Single successor jump cases
                // Just assign 1.0
                AssignLikelihoodJump(block);
                break;

            case BBJ_COND:
            case BBJ_SWITCH:
            {
                // Repair if either likelihoods are inconsistent or block weight is zero.
                //
                weight_t const sum        = SumOutgoingLikelihoods(block);
                bool const     consistent = Compiler::fgProfileWeightsEqual(sum, 1.0, epsilon);
                bool const     zero       = Compiler::fgProfileWeightsEqual(block->bbWeight, 0.0, epsilon);

                if (consistent && !zero)
                {
                    // Leave as is.
                    break;
                }

                JITDUMP("Repairing likelihoods in " FMT_BB, block->bbNum);
                if (!consistent)
                {
                    JITDUMP("; existing likelihood sum: " FMT_WT, sum);
                }
                if (zero)
                {
                    JITDUMP("; zero weight block");
                }
                JITDUMP("\n");

                if (block->KindIs(BBJ_COND))
                {
                    AssignLikelihoodCond(block);
                }
                else
                {
                    AssignLikelihoodSwitch(block);
                }

                break;
            }

            default:
                unreached();
        }
    }
}

//------------------------------------------------------------------------
// BlendLikelihoods: if a node has existing likelihoods that differ from
//   the heuristic likelihoods, blend the heuristic prediction with the
//   current prediction
//
// Notes:
//
//   Blend is weighted 95% existing / 5% heuristics
//
//   If a node's existing likelihoods don't sum to 1.0:
//     * if sum is zero, just run heuristics
//     * if sum is nonzero, scale that up and then blend
//
void ProfileSynthesis::BlendLikelihoods()
{
    JITDUMP("Blending existing likelihoods with heuristics\n");
    WeightVector likelihoods(m_comp->getAllocator(CMK_Pgo));

    for (BasicBlock* const block : m_comp->Blocks())
    {
        switch (block->GetKind())
        {
            case BBJ_THROW:
            case BBJ_RETURN:
            case BBJ_EHFINALLYRET:
            case BBJ_EHFAULTRET:
                // No successor cases
                // Nothing to do.
                break;

            case BBJ_CALLFINALLY:
            case BBJ_ALWAYS:
            case BBJ_CALLFINALLYRET:
            case BBJ_LEAVE:
            case BBJ_EHCATCHRET:
            case BBJ_EHFILTERRET:
                // Single successor jump cases
                // Just assign 1.0
                AssignLikelihoodJump(block);
                break;

            case BBJ_COND:
            case BBJ_SWITCH:
            {
                // Capture the existing weights and assign new likelihoods based on synthesis.
                //
                weight_t const sum        = SumOutgoingLikelihoods(block, &likelihoods);
                bool const     unlikely   = Compiler::fgProfileWeightsEqual(sum, 0.0, epsilon);
                bool const     consistent = Compiler::fgProfileWeightsEqual(sum, 1.0, epsilon);
                bool const     zero       = Compiler::fgProfileWeightsEqual(block->bbWeight, 0.0, epsilon);

                if (block->KindIs(BBJ_COND))
                {
                    AssignLikelihoodCond(block);
                }
                else
                {
                    AssignLikelihoodSwitch(block);
                }

                if (unlikely || zero)
                {
                    // Existing likelihood was zero, or profile weight was zero. Just use synthesis likelihoods.
                    //
                    JITDUMP("%s in " FMT_BB " was zero, using synthesized likelihoods\n",
                            unlikely ? "Existing likelihood" : "Block weight", block->bbNum);
                    break;
                }

                WeightVector::iterator iter;

                if (!Compiler::fgProfileWeightsEqual(sum, 1.0, epsilon))
                {
                    // Existing likelihood was too low or too high. Scale.
                    //
                    weight_t scale = 1.0 / sum;
                    JITDUMP("Scaling old likelihoods in " FMT_BB " by " FMT_WT "\n", block->bbNum, scale);
                    for (iter = likelihoods.begin(); iter != likelihoods.end(); iter++)
                    {
                        *iter *= scale;
                    }
                }

                // Blend
                //
                JITDUMP("Blending likelihoods in " FMT_BB " with blend factor " FMT_WT " \n", block->bbNum,
                        m_blendFactor);
                iter = likelihoods.begin();
                for (FlowEdge* const succEdge : block->SuccEdges())
                {
                    weight_t newLikelihood = succEdge->getLikelihood();
                    weight_t oldLikelihood = *iter;

                    succEdge->setLikelihood(((1.0 - m_blendFactor) * oldLikelihood) + (m_blendFactor * newLikelihood));
                    BasicBlock* const succBlock = succEdge->getDestinationBlock();
                    JITDUMP(FMT_BB " -> " FMT_BB " was " FMT_WT " now " FMT_WT "\n", block->bbNum, succBlock->bbNum,
                            oldLikelihood, succEdge->getLikelihood());

                    iter++;
                }
                break;
            }

            default:
                unreached();
        }
    }
}

//------------------------------------------------------------------------
// ClearLikelihoods: unset likelihoods on all edges
//
void ProfileSynthesis::ClearLikelihoods()
{
    for (BasicBlock* const block : m_comp->Blocks())
    {
        for (FlowEdge* const succEdge : block->SuccEdges())
        {
            succEdge->clearLikelihood();
        }
    }
}

//------------------------------------------------------------------------
// FindCyclicProbabilities: for each loop, compute how much flow returns
//   to the loop head given one external count.
//
void ProfileSynthesis::ComputeCyclicProbabilities()
{
    // Walk loops in post order to visit inner loops before outer loops.
    for (FlowGraphNaturalLoop* loop : m_loops->InPostOrder())
    {
        ComputeCyclicProbabilities(loop);
    }
}

//------------------------------------------------------------------------
// HasMeasuredLikelihoods: determine if the current edge likelihoods
//   were derived from measured profile data.
//
// Returns:
//   true if the method has profile weights from an actual profile
//   (possibly repaired), rather than from synthesis.
//
bool ProfileSynthesis::HasMeasuredLikelihoods() const
{
    if (!m_comp->fgPgoHaveWeights)
    {
        return false;
    }

    switch (m_comp->fgPgoSource)
    {
        case ICorJitInfo::PgoSource::Static:
        case ICorJitInfo::PgoSource::Dynamic:
        case ICorJitInfo::PgoSource::Blend:
        case ICorJitInfo::PgoSource::Text:
        case ICorJitInfo::PgoSource::Sampling:
            return true;

        default:
            return false;
    }
}

//------------------------------------------------------------------------
// ComputeMeasuredLoopCaps: when repairing measured profile data, determine
//   the cyclic weight cap for each loop from its measured iteration count.
//
// Notes:
//   Loops are capped only if their cyclic weight exceeds cappedLikelihood.
//   This happens either for loops that genuinely iterate many times, or for
//   loops whose exits were never counted (e.g. a Tier0 method that switched
//   to OSR while in the loop). In both cases the measured iteration count
//   (header weight per unit of flow entering the loop) is the best estimate,
//   so use it as the cap instead of the default.
//
//   Must be called before ComputeCyclicProbabilities, while the block weights
//   still reflect the measured data.
//
void ProfileSynthesis::ComputeMeasuredLoopCaps()
{
    if (m_loops->NumLoops() == 0)
    {
        return;
    }

    m_measuredLoopCaps       = new (m_comp, CMK_Pgo) weight_t[m_loops->NumLoops()];
    m_measuredLoopCapApplied = new (m_comp, CMK_Pgo) bool[m_loops->NumLoops()]{};

    for (FlowGraphNaturalLoop* const loop : m_loops->InPostOrder())
    {
        BasicBlock* const header       = loop->GetHeader();
        weight_t const    headerWeight = header->bbWeight;
        weight_t          entryWeight  = 0;

        for (FlowEdge* const edge : loop->EntryEdges())
        {
            entryWeight += edge->getLikelyWeight();
        }

        // If the header is the method entry, flow also enters the loop from the method
        // entry. Estimate that as the header weight not accounted for by its predecessors.
        //
        if (header == m_entryBlock)
        {
            weight_t predWeight = 0;
            for (FlowEdge* const edge : header->PredEdges())
            {
                predWeight += edge->getLikelyWeight();
            }

            entryWeight += max(0.0, headerWeight - predWeight);
        }

        weight_t cap = cappedLikelihood;

        // A cap of zero (no measured iterations) cannot be achieved by adjusting
        // loop exits, so assume at least minRepairCap.
        //
        if ((entryWeight > 0) && (headerWeight >= entryWeight))
        {
            cap = max(minRepairCap, min(1.0 - (entryWeight / headerWeight), maxRepairCap));
        }

        JITDUMP("Measured cap for loop at " FMT_BB " is " FMT_WT " (measured iterations " FMT_WT ")\n", header->bbNum,
                cap, (entryWeight > 0) ? (headerWeight / entryWeight) : 0.0);

        m_measuredLoopCaps[loop->GetIndex()] = cap;
    }
}

//------------------------------------------------------------------------
// ComputeCyclicProbabilities: for a given loop, compute how much flow returns
//   to the loop head given one external count.
//
// Arguments:
//   loop -- loop to compute cyclic probabilities for
//
void ProfileSynthesis::ComputeCyclicProbabilities(FlowGraphNaturalLoop* loop)
{
    // If a loop has no back edge, then bypass the below and
    // cap the probability.
    //
    // If all loop exit edges are zero likelihood, this loop
    // is effectively infinite, so do likewise.
    //
    // We may not be able to produce consistent counts for
    // this flow graph, so make a note.
    //
    bool hasExit       = false;
    bool hasLikelyExit = false;

    for (FlowEdge* const exitEdge : loop->ExitEdges())
    {
        hasExit = true;
        if (exitEdge->getLikelihood() > 0)
        {
            hasLikelyExit = true;
            break;
        }
    }

    if (!hasLikelyExit)
    {
        JITDUMP("Loop headed by " FMT_BB " has %s exit edges (is infinite)\n", loop->GetHeader()->bbNum,
                hasExit ? "no likely" : "no");
        m_hasInfiniteLoop = true;
    }

    // Initialize
    //
    loop->VisitLoopBlocks([](BasicBlock* loopBlock) {
        loopBlock->bbWeight = 0.0;
        return BasicBlockVisit::Continue;
    });

    // Process loop blocks in RPO. Just takes one pass through the loop blocks
    // as any cyclic contributions are handled by cyclic probabilities.
    //
    loop->VisitLoopBlocksReversePostOrder([=](BasicBlock* block) {
        // Loop head gets external count of 1
        //
        if (block == loop->GetHeader())
        {
            JITDUMP("ccp: " FMT_BB " :: 1.0 (header)\n", block->bbNum);
            block->bbWeight = 1.0;
        }
        else
        {
            FlowGraphNaturalLoop* const nestedLoop = m_loops->GetLoopByHeader(block);

            if (nestedLoop != nullptr)
            {
                // We should have figured this out already.
                //
                assert(m_cyclicProbabilities[nestedLoop->GetIndex()] != 0);

                // Sum entry edges, multiply by Cp
                //
                weight_t newWeight = 0.0;

                for (FlowEdge* const edge : nestedLoop->EntryEdges())
                {
                    newWeight += edge->getLikelyWeight();
                }

                newWeight *= m_cyclicProbabilities[nestedLoop->GetIndex()];
                block->bbWeight = newWeight;

                JITDUMP("ccp: " FMT_BB " :: " FMT_WT " (nested header)\n", block->bbNum, newWeight);
            }
            else
            {
                weight_t newWeight = 0.0;

                for (FlowEdge* const edge : block->PredEdges())
                {
                    BasicBlock* const sourceBlock = edge->getSourceBlock();

                    // Ignore flow from preds not in the loop.
                    // This can happen if there are unreachable blocks that flow into the loop.
                    //
                    if (loop->ContainsBlock(sourceBlock))
                    {
                        newWeight += edge->getLikelyWeight();
                    }
                }

                block->bbWeight = newWeight;

                JITDUMP("ccp: " FMT_BB " :: " FMT_WT "\n", block->bbNum, newWeight);
            }
        }

        return BasicBlockVisit::Continue;
    });

    // Now look at cyclic flow back to the head block.
    //
    weight_t cyclicWeight    = 0;
    bool     capped          = false;
    bool     withinTolerance = false;

    for (FlowEdge* const edge : loop->BackEdges())
    {
        JITDUMP("ccp backedge " FMT_BB " (" FMT_WT ") -> " FMT_BB " likelihood " FMT_WT "\n",
                edge->getSourceBlock()->bbNum, edge->getSourceBlock()->bbWeight, loop->GetHeader()->bbNum,
                edge->getLikelihood());

        cyclicWeight += edge->getLikelyWeight();
    }

    // Allow for a bit of rounding error, but not too much.
    // (todo: decrease loop gain if we are in a deep nest?)
    // assert(cyclicWeight <= 1.01);
    //
    // When repairing measured data, a loop that would be capped is instead capped at its
    // measured iteration count, which may be above or below the default cap. Once a loop
    // is capped this way, it stays capped this way on retries. On retries, allow for a bit
    // of rounding error after the capped loop exit likelihood was adjusted.
    //
    // When re-solving measured likelihoods, the cap is raised (again allowing for a bit of
    // rounding error), except for loops with essentially no exit flow (beyond the raised
    // cap, allowing for rounding), as there is no measured iteration count to preserve.
    //
    weight_t cap   = m_cappedLikelihood;
    weight_t slack = 0.0;

    if (m_cappedLikelihood > cappedLikelihood)
    {
        slack = (1.0 - m_cappedLikelihood) * repairCapTolerance;

        if (cyclicWeight > (m_cappedLikelihood + slack))
        {
            cap   = cappedLikelihood;
            slack = 0.0;
        }
    }

    if (m_measuredLoopCaps != nullptr)
    {
        unsigned const index = loop->GetIndex();

        if ((cyclicWeight > cap) || m_measuredLoopCapApplied[index])
        {
            cap                             = m_measuredLoopCaps[index];
            m_measuredLoopCapApplied[index] = true;
        }

        if (m_isRetry)
        {
            slack = (1.0 - cap) * repairCapTolerance;
        }
    }

    if (cyclicWeight > (cap + slack))
    {
        JITDUMP("Cyclic weight " FMT_WT " > " FMT_WT "(cap) -- will reduce to cap\n", cyclicWeight, cap);
        capped       = true;
        cyclicWeight = cap;
        m_cappedCyclicProbabilities++;
    }
    else if (cyclicWeight > cap)
    {
        // Close enough that we can just adjust an exit to carry off the small excess
        // (as below), without flagging the result as approximate.
        //
        JITDUMP("Cyclic weight " FMT_WT " is within tolerance of " FMT_WT "(cap)\n", cyclicWeight, cap);
        withinTolerance = true;
        cyclicWeight    = cap;
    }

    // Note this value is not actually a probability; it is the expected
    // iteration count of the loop.
    //
    weight_t const cyclicProbability = 1.0 / (1.0 - cyclicWeight);

    JITDUMP("For loop at " FMT_BB " cyclic weight is " FMT_WT " cyclic probability is " FMT_WT "%s%s\n",
            loop->GetHeader()->bbNum, cyclicWeight, cyclicProbability, capped ? " [capped]" : "",
            loop->ContainsImproperHeader() ? " [likely underestimated, (loop contains improper loop)]" : "");

    m_cyclicProbabilities[loop->GetIndex()] = cyclicProbability;

    // Try and adjust loop exit likelihood to reflect capping.
    // If there are multiple exits we just adjust the first one we can. This is somewhat arbitrary.
    // If there are no exits, there's nothing we can do.
    //
    if ((capped || withinTolerance) && (loop->ExitEdges().size() > 0))
    {
        // Figure out how much flow exits the loop with the capped probability
        // and current block frequencies and exit likelihoods.
        //
        weight_t cappedExitWeight = 0.0;

        for (FlowEdge* const exitEdge : loop->ExitEdges())
        {
            BasicBlock* const exitBlock          = exitEdge->getSourceBlock();
            weight_t const    exitBlockFrequency = exitBlock->bbWeight;
            weight_t const    exitBlockWeight    = exitBlockFrequency * cyclicProbability;
            weight_t const    exitWeight         = exitEdge->getLikelihood() * exitBlockWeight;
            cappedExitWeight += exitWeight;
            JITDUMP("Exit from " FMT_BB " has weight " FMT_WT "\n", exitBlock->bbNum, exitWeight);
        }

        JITDUMP("Total exit weight " FMT_WT "\n", cappedExitWeight);

        // We should end up with a value less than one since we input one unit of flow into the
        // loop and are artificially capping the iteration count of the loop, so less weight is
        // now flowing out than in. However because of rounding we might end up near or a bit over 1.0.
        //
        if ((cappedExitWeight + epsilon) < 1.0)
        {
            // We want to increase the exit likelihood of one exit block to create
            // additional flow out of the loop. Figure out how much we need.
            //
            weight_t const missingExitWeight = 1.0 - cappedExitWeight;
            JITDUMP("Loop exit flow deficit from capping is " FMT_WT "\n", missingExitWeight);

            bool adjustedExit = false;

            // When repairing measured data, prefer exits that are not also exits from child loops,
            // since adjusting those also reduces the child loop's iteration count, so that less
            // flow reaches the exit than we planned for, and retries converge slowly.
            //
            auto isInChildLoop = [loop](BasicBlock* block) {
                for (FlowGraphNaturalLoop* child = loop->GetChild(); child != nullptr; child = child->GetSibling())
                {
                    if (child->ContainsBlock(block))
                    {
                        return true;
                    }
                }
                return false;
            };

            // When within tolerance, don't adjust exits from child loops, as the (already computed)
            // child loop cyclic probability would then be stale, and there is no retry to fix it.
            //
            bool const preferOuterExits =
                ((m_measuredLoopCaps != nullptr) || withinTolerance) && (loop->GetChild() != nullptr);
            unsigned const numPasses = (withinTolerance && (loop->GetChild() != nullptr)) ? 1 : 2;

            for (unsigned pass = preferOuterExits ? 0 : 1; (pass < numPasses) && !adjustedExit; pass++)
            {
                for (FlowEdge* const exitEdge : loop->ExitEdges())
                {
                    // Does this block have enough weight that it can supply all the missing weight?
                    //
                    BasicBlock* const exitBlock          = exitEdge->getSourceBlock();
                    weight_t const    exitBlockFrequency = exitBlock->bbWeight;
                    weight_t const    exitBlockWeight    = exitBlockFrequency * cyclicProbability;
                    weight_t const    currentExitWeight  = exitEdge->getLikelihood() * exitBlockWeight;

                    if ((pass == 0) && isInChildLoop(exitBlock))
                    {
                        continue;
                    }

                    // TODO: consider preferring exits that do not also exit child loops in all cases
                    // (currently only done when repairing measured data). Seems like we ought
                    // to adjust an edge's likelihoods at most once.
                    //
                    if (exitBlock->KindIs(BBJ_COND) && (exitBlockWeight > (missingExitWeight + currentExitWeight)))
                    {
                        JITDUMP("Will adjust likelihood of the exit edge from loop exit block " FMT_BB
                                " to reflect capping; current likelihood is " FMT_WT "\n",
                                exitBlock->bbNum, exitEdge->getLikelihood());

                        FlowEdge* const trueEdge           = exitBlock->GetTrueEdge();
                        FlowEdge* const falseEdge          = exitBlock->GetFalseEdge();
                        weight_t const  exitLikelihood     = (missingExitWeight + currentExitWeight) / exitBlockWeight;
                        weight_t const  continueLikelihood = 1.0 - exitLikelihood;

                        // We are making it more likely that the loop exits, so the new exit likelihood
                        // should be greater than the old.
                        //
                        assert(exitLikelihood > exitEdge->getLikelihood());

                        if (trueEdge == exitEdge)
                        {
                            trueEdge->setLikelihood(exitLikelihood);
                            falseEdge->setLikelihood(continueLikelihood);
                        }
                        else
                        {
                            assert(falseEdge == exitEdge);
                            trueEdge->setLikelihood(continueLikelihood);
                            falseEdge->setLikelihood(exitLikelihood);
                        }
                        adjustedExit = true;

                        JITDUMP("New likelihood is  " FMT_WT "\n", exitEdge->getLikelihood());
                        break;
                    }
                }
            }

            if (!adjustedExit)
            {
                // Possibly we could have fixed things up by adjusting more than one exit?
                //
                JITDUMP("Unable to find suitable exit to carry off capped flow\n");
                m_unadjustedCappedLoops = true;

                if (withinTolerance)
                {
                    m_cappedCyclicProbabilities++;
                }
            }
        }
        else
        {
            JITDUMP("Exit weight comparable or above 1.0, leaving as is\n");
        }
    }
}

//------------------------------------------------------------------------
// fgAssignInputWeights: provide initial profile weights for all blocks
//
// Arguments:
//   entryBlockWeight - total flow (including method call count) into the entry block
//
// Notes:
//   For finallys we will pick up new entry weights when we process
//   the subtree that can invoke them normally.
//
//   Option is used to determine the entry weight, so that the
//   absolute values of weights does not change dramatically.
//
//   Some parts of the jit are sensitive to the absolute weights.
//
void ProfileSynthesis::AssignInputWeights(weight_t entryBlockWeight)
{
    // Determine input weight for method entry.
    // Ideally, we'd use fgCalledCount, but it may not be available yet.
    //
    weight_t                    entryWeight = entryBlockWeight;
    FlowGraphNaturalLoop* const loop        = m_loops->GetLoopByHeader(m_entryBlock);

    if (loop != nullptr)
    {
        const weight_t cyclicProbability = m_cyclicProbabilities[loop->GetIndex()];
        assert(cyclicProbability != BB_ZERO_WEIGHT);
        entryWeight /= cyclicProbability;
    }

    // Fall back to BB_UNITY_WEIGHT if we have zero entry weight
    //
    if (Compiler::fgProfileWeightsEqual(entryWeight, BB_ZERO_WEIGHT, epsilon))
    {
        entryWeight = BB_UNITY_WEIGHT;
    }

    // Reset existing weights
    //
    for (BasicBlock* block : m_comp->Blocks())
    {
        block->setBBProfileWeight(0.0);
    }

    // Set entry weight
    //
    JITDUMP("Synthesis: entry " FMT_BB " has input weight " FMT_WT "\n", m_entryBlock->bbNum, entryWeight);
    m_entryBlock->setBBProfileWeight(entryWeight);

    // Determine input weight for EH regions, if any.
    //
    weight_t ehWeight = exceptionWeight;

#ifdef DEBUG
    if (JitConfig.JitSynthesisExceptionWeight() != nullptr)
    {
        ConfigDoubleArray JitSynthesisExceptionWeightArray;
        JitSynthesisExceptionWeightArray.EnsureInit(JitConfig.JitSynthesisExceptionWeight());
        weight_t newFactor = JitSynthesisExceptionWeightArray.GetData()[0];

        if ((newFactor >= 0) && (newFactor <= 1.0))
        {
            ehWeight = newFactor;
        }
    }
#endif

    JITDUMP("Synthesis: exception weight " FMT_WT "\n", ehWeight);

    if (ehWeight != 0)
    {
        // We can't inline methods with EH. Inlinees share the parent
        // EH tab, so we can't rely on the EH table being empty.
        //
        if (!m_comp->compIsForInlining())
        {
            for (EHblkDsc* const HBtab : EHClauses(m_comp))
            {
                // Only set weights on the filter/handler entries
                // if the associated try is reachable.
                //
                BasicBlock* const tryBlock = HBtab->ebdTryBeg;
                if (!m_dfsTree->Contains(tryBlock))
                {
                    continue;
                }

                if (HBtab->HasFilter())
                {
                    HBtab->ebdFilter->setBBProfileWeight(ehWeight);
                }

                HBtab->ebdHndBeg->setBBProfileWeight(ehWeight);
            }
        }
    }
}

//------------------------------------------------------------------------
// ComputeBlockWeights: compute weights for all blocks
//   based on input weights, edge likelihoods, and cyclic probabilities
//
void ProfileSynthesis::ComputeBlockWeights()
{
    JITDUMP("Computing block weights\n");

    bool useSolver = true;

#ifdef DEBUG
    useSolver = JitConfig.JitSynthesisUseSolver() > 0;
#endif

    if (useSolver)
    {
        GaussSeidelSolver();
        return;
    }

    for (unsigned i = m_dfsTree->GetPostOrderCount(); i != 0; i--)
    {
        BasicBlock* block = m_dfsTree->GetPostOrder(i - 1);
        ComputeBlockWeight(block);
    }

    m_approximate = (m_cappedCyclicProbabilities) || (m_improperLoopHeaders > 0);
}

//------------------------------------------------------------------------
// ComputeBlockWeight: compute weight for a given block
//
// Arguments:
//    block: block in question
//
void ProfileSynthesis::ComputeBlockWeight(BasicBlock* block)
{
    FlowGraphNaturalLoop* const loop      = m_loops->GetLoopByHeader(block);
    weight_t                    newWeight = block->bbWeight;
    const char*                 kind      = "";

    if (loop != nullptr)
    {
        // Sum all entry edges that aren't EH flow
        //
        for (FlowEdge* const edge : loop->EntryEdges())
        {
            if (BasicBlock::sameHndRegion(block, edge->getSourceBlock()))
            {
                newWeight += edge->getLikelyWeight();
            }
        }

        // Scale by cyclic probability
        //
        newWeight *= m_cyclicProbabilities[loop->GetIndex()];
        kind = " (loop head)";
    }
    else
    {
        // Sum all incoming edges that aren't EH flow.
        //
        for (FlowEdge* const edge : block->PredEdges())
        {
            if (BasicBlock::sameHndRegion(block, edge->getSourceBlock()))
            {
                newWeight += edge->getLikelyWeight();
            }
        }
    }

    block->setBBProfileWeight(newWeight);
    JITDUMP("cbw%s: " FMT_BB " :: " FMT_WT "\n", kind, block->bbNum, block->bbWeight);

    // If we're at the start of try in a try/finally, update the finally
    // entry to reflect the proper weight.
    //
    if (m_comp->bbIsTryBeg(block))
    {
        EHblkDsc* const HBtab = m_comp->ehGetBlockTryDsc(block);

        if (HBtab->HasFinallyHandler())
        {
            BasicBlock* const finallyEntry = HBtab->ebdHndBeg;
            finallyEntry->setBBProfileWeight(newWeight);
            kind = " (finally)";
            JITDUMP("cbw%s: " FMT_BB " :: " FMT_WT "\n", kind, finallyEntry->bbNum, finallyEntry->bbWeight);
        }
    }
}

//------------------------------------------------------------------------
// GaussSeidelSolver: solve for block weights iteratively
//
void ProfileSynthesis::GaussSeidelSolver()
{
    // The computed block weights.
    //
    jitstd::vector<weight_t> countVector(m_comp->fgBBNumMax + 1, 0, m_comp->getAllocator(CMK_Pgo));

    // The algorithm.
    //
    bool                          converged            = false;
    weight_t                      previousResidual     = 0;
    weight_t                      residual             = 0;
    weight_t                      relResidual          = 0;
    weight_t                      oldRelResidual       = 0;
    weight_t                      eigenvalue           = 0;
    weight_t const                stopRelResidual      = 0.001;
    BasicBlock*                   residualBlock        = nullptr;
    BasicBlock*                   relResidualBlock     = nullptr;
    const FlowGraphDfsTree* const dfs                  = m_loops->GetDfsTree();
    unsigned const                blockCount           = dfs->GetPostOrderCount();
    bool                          checkEntryExitWeight = true;
    bool const                    showDetails          = false;
    bool const                    callFinalliesCreated = m_comp->fgImportDone;

    JITDUMP("Synthesis solver: flow graph has %u improper loop headers\n", m_improperLoopHeaders);

    // This is an iterative solver, and it may require a lot of iterations
    // to converge. We don't have time for that, so we will give up
    // fairly quickly.
    //
    // This can be mitigated somewhat by using blend mode for repairs, as that tends
    // to shift likelihoods off of the extremes (say 0.999) can lead to high
    // iteration counts.
    //
    // If we have existing inconsistent data, we might consider starting from
    // that data, rather than from mostly 0.
    //
    // It is possible that a more sophisticated solver (say GMRES or BiCGStab)
    // might be more effective and run in acceptable time.
    //
    unsigned const iterationLimit = (m_improperLoopHeaders > 0) ? maxSolverIterations : 1;

    // Push weights forward in flow, iterate until convergence.
    //
    unsigned i = 0;
    for (; i < iterationLimit; i++)
    {
        residualBlock    = nullptr;
        relResidualBlock = nullptr;
        residual         = 0;
        relResidual      = 0;

        weight_t entryWeight = 0;
        weight_t exitWeight  = 0;

        // Compute new counts based on Gauss-Seidel iteration
        //
        // Todo: after 1st iteration we can start at the postorder
        // num of the first improper SCC block, as anything "above"
        // this will no longer change.
        //
        // Likewise we can stop at the postorder num of the last block that is
        // part of any improper SCC, if we knew what that was,
        // and only run through the tail blocks on the last iteration.
        //
        // (or more generally we can go SCC by SCC...)
        //
        for (unsigned j = m_dfsTree->GetPostOrderCount(); j != 0; j--)
        {
            BasicBlock* const block     = dfs->GetPostOrder(j - 1);
            weight_t          newWeight = 0;

            // If there's a block in a try, we can't expect to see
            // entry and exit weights agree.
            //
            checkEntryExitWeight &= !block->hasTryIndex();

            // Some blocks have additional profile weights that don't come from flow edges.
            //
            if (block == m_entryBlock)
            {
                newWeight   = block->bbWeight;
                entryWeight = newWeight;
            }
            else
            {
                EHblkDsc* const ehDsc = m_comp->ehGetBlockHndDsc(block);

                if (ehDsc != nullptr)
                {
                    if (ehDsc->HasFilter() && (block == ehDsc->ebdFilter))
                    {
                        newWeight = block->bbWeight;
                    }
                    else if (block == ehDsc->ebdHndBeg)
                    {
                        newWeight = block->bbWeight;

                        // If we haven't added flow edges into/out of finallies yet,
                        // add in the weight of their corresponding try regions.
                        //
                        if (!callFinalliesCreated && ehDsc->HasFinallyHandler())
                        {
                            newWeight += countVector[ehDsc->ebdTryBeg->bbNum];
                        }
                    }
                }
            }

            // Blocks with no preds are simple to handle
            //
            if (block->bbPreds != nullptr)
            {
                // Leverage Cp for existing loop headers, provided that
                // all contained loops are proper.
                //
                // This is an optimization to speed convergence.
                //
                FlowGraphNaturalLoop* const loop = m_loops->GetLoopByHeader(block);

                if ((loop != nullptr) && !loop->ContainsImproperHeader())
                {
                    // Sum all entry edges that aren't EH flow
                    //
                    for (FlowEdge* const edge : loop->EntryEdges())
                    {
                        BasicBlock* const predBlock = edge->getSourceBlock();
                        newWeight += edge->getLikelihood() * countVector[predBlock->bbNum];
                    }

                    // Scale by cyclic probability
                    //
                    newWeight *= m_cyclicProbabilities[loop->GetIndex()];
                }
                else
                {
                    if ((loop != nullptr) && showDetails)
                    {
                        JITDUMP(" .. not using Cp for " FMT_BB "; loop contains improper header\n", block->bbNum);
                    }

                    // A self-edge that's part of a bigger SCC may
                    // not be detected as simple loop.
                    //
                    FlowEdge* selfEdge = nullptr;

                    for (FlowEdge* const edge : block->PredEdges())
                    {
                        BasicBlock* const predBlock = edge->getSourceBlock();

                        if (predBlock == block)
                        {
                            // We might see a degenerate self BBJ_COND. Hopefully not.
                            //
                            assert(selfEdge == nullptr);
                            selfEdge = edge;
                            continue;
                        }

                        newWeight += edge->getLikelihood() * countVector[predBlock->bbNum];
                    }

                    if (selfEdge != nullptr)
                    {
                        weight_t selfLikelihood = selfEdge->getLikelihood();
                        if (selfLikelihood > cappedLikelihood)
                        {
                            m_cappedCyclicProbabilities++;
                            selfLikelihood = cappedLikelihood;
                        }
                        newWeight = newWeight / (1.0 - selfLikelihood);
                    }
                }
            }

            // Note we can't use SOR to accelerate convergence, as our coefficient matrix is an M-matrix
            // and so it is risky to use \omega > 1 -- our dominant eigenvalue may be very close to 1.
            // Also even if safe, SOR may over-correct and give negative results.
            //
            weight_t const oldWeight = countVector[block->bbNum];
            weight_t const change    = newWeight - oldWeight;

            // Hence counts will not decrease.
            //
            assert(change >= 0);

            bool isExit = false;
            if (checkEntryExitWeight)
            {
                if (block->KindIs(BBJ_RETURN))
                {
                    exitWeight += newWeight;
                    isExit = true;
                }
                else if (block->KindIs(BBJ_THROW))
                {
                    if (!block->hasTryIndex())
                    {
                        exitWeight += newWeight;
                        isExit = true;
                    }
                }
            }

            if (showDetails)
            {
                JITDUMP("iteration %u: " FMT_BB " :: old " FMT_WT " new " FMT_WT " change " FMT_WT "%s\n", i,
                        block->bbNum, oldWeight, newWeight, change, isExit ? " [exit]" : "");
            }

            countVector[block->bbNum] = newWeight;

            // Remember max absolute and relative change
            // (note rel residual will be as large as 1e9 at times, that's ok)
            //
            // Note we are using a "point" bound here ("infinity norm") rather than say
            // computing the L2-norm of the entire residual vector.
            //
            // Avoid dividing by zero if oldWeight is very small.
            //
            weight_t const blockRelResidual = change / max(oldWeight, 1e-12);

            if ((relResidualBlock == nullptr) || (blockRelResidual > relResidual))
            {
                relResidual      = blockRelResidual;
                relResidualBlock = block;
            }

            if ((residualBlock == nullptr) || (change > residual))
            {
                residual      = change;
                residualBlock = block;
            }

            if (newWeight >= maxCount)
            {
                JITDUMP("count overflow in " FMT_BB ": " FMT_WT "\n", block->bbNum, newWeight);
                m_overflow = true;
            }
        }

        // If there were no improper headers, we will have converged in one pass
        // (profile may still be inconsistent, if there were capped cyclic probabilities).
        // If synthesis is running after the importer (in other words, we aren't building the initial profile),
        // it has only one shot at establishing consistency until the profile is flagged as inconsistent,
        // so check for entry/exit weight balance here to indicate if the profile converged.
        if (m_improperLoopHeaders == 0)
        {
            converged = !m_comp->fgImportDone || m_comp->fgProfileWeightsConsistent(entryWeight, exitWeight);
            break;
        }

        // Compute the relative entry/exit "residual", if we have reason to believe it
        // should balance.
        //
        if (checkEntryExitWeight)
        {
            // we can see slight overflow here in the exit residual, so use abs
            //
            weight_t const entryExitResidual = fabs(entryWeight - exitWeight);
            JITDUMP("Entry weight " FMT_WT " exit weight " FMT_WT " residual " FMT_WT "\n", entryWeight, exitWeight,
                    entryExitResidual);
            weight_t const entryExitRelResidual = entryExitResidual / entryWeight;
            assert(entryExitRelResidual >= 0);

            if (entryExitRelResidual > relResidual)
            {
                relResidual      = entryExitRelResidual;
                relResidualBlock = m_entryBlock;
            }
        }

        JITDUMP("iteration %u: max residual is at " FMT_BB " : " FMT_WT "\n", i, residualBlock->bbNum, residual);
        JITDUMP("iteration %u: max rel residual is at " FMT_BB " : " FMT_WT "\n", i, relResidualBlock->bbNum,
                relResidual);

        // If max relative residual is sufficiently small, then stop.
        //
        if (relResidual < stopRelResidual)
        {
            converged = true;
            break;
        }

        if (m_overflow)
        {
            break;
        }

        // If we have been iterating for a bit, estimate the dominant GS
        // eigenvalue. (we might want to start with Jacobi iterations
        // to get the Jacobi eigenvalue instead).
        //
        if ((i > 3) && (oldRelResidual > 0))
        {
            eigenvalue = relResidual / oldRelResidual;
            JITDUMP(" eigenvalue " FMT_WT, eigenvalue);
        }
        JITDUMP("\n");
        oldRelResidual = relResidual;
    }

    JITDUMP("%s at iteration %u rel residual " FMT_WT " eigenvalue " FMT_WT "\n",
            converged ? "converged" : "failed to converge", i, relResidual, eigenvalue);

    // Propagate the computed weights to the blocks.
    //
    for (unsigned j = m_dfsTree->GetPostOrderCount(); j != 0; j--)
    {
        BasicBlock* const block = dfs->GetPostOrder(j - 1);
        block->setBBProfileWeight(max(0.0, countVector[block->bbNum]));
    }

    m_approximate = !converged || (m_cappedCyclicProbabilities > 0);
}
