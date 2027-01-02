// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

/*XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX
XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX
XX                                                                           XX
XX                              OptCSE                                       XX
XX                                                                           XX
XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX
XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX
*/

#include "jitpch.h"
#include "jitstd/algorithm.h"
#ifdef _MSC_VER
#pragma hdrstop
#endif

#include "optcse.h"
#include "ssabuilder.h"

#ifdef DEBUG
#define RLDUMP(...)                                                                                                    \
    {                                                                                                                  \
        if (m_verbose)                                                                                                 \
            logf(__VA_ARGS__);                                                                                         \
    }
#define RLDUMPEXEC(x)                                                                                                  \
    {                                                                                                                  \
        if (m_verbose)                                                                                                 \
            x;                                                                                                         \
    }
#else
#define RLDUMP(...)
#define RLDUMPEXEC(x)
#endif

/* static */
const size_t Compiler::s_optCSEhashSizeInitial  = EXPSET_SZ * 2;
const size_t Compiler::s_optCSEhashGrowthFactor = 2;
const size_t Compiler::s_optCSEhashBucketSize   = 4;

/*****************************************************************************
 *
 *  We've found all the candidates, build the index for easy access.
 */

void Compiler::optCSEstop()
{
    if (optCSECandidateCount == 0)
    {
        return;
    }

    CSEdsc*  dsc;
    CSEdsc** ptr;
    size_t   cnt;

    optCSEtab = new (this, CMK_CSE) CSEdsc*[optCSECandidateCount]();

    for (cnt = optCSEhashSize, ptr = optCSEhash; cnt; cnt--, ptr++)
    {
        for (dsc = *ptr; dsc; dsc = dsc->csdNextInBucket)
        {
            if (dsc->csdIndex)
            {
                noway_assert((unsigned)dsc->csdIndex <= optCSECandidateCount);
                if (optCSEtab[dsc->csdIndex - 1] == nullptr)
                {
                    optCSEtab[dsc->csdIndex - 1] = dsc;
                }
            }
        }
    }

#ifdef DEBUG
    for (cnt = 0; cnt < optCSECandidateCount; cnt++)
    {
        noway_assert(optCSEtab[cnt] != nullptr);
    }
#endif
}

/*****************************************************************************
 *
 *  Return the descriptor for the CSE with the given index.
 */

inline CSEdsc* Compiler::optCSEfindDsc(unsigned index)
{
    noway_assert(index);
    noway_assert(index <= optCSECandidateCount);
    noway_assert(optCSEtab[index - 1]);

    return optCSEtab[index - 1];
}

//------------------------------------------------------------------------
// Compiler::optUnmarkCSE
//
// Arguments:
//    tree  - A sub tree that originally was part of a CSE use
//            that we are currently in the process of removing.
//
// Return Value:
//    Returns true if we can safely remove the 'tree' node.
//    Returns false if the node is a CSE def that the caller
//    needs to extract and preserve.
//
// Notes:
//    If 'tree' is a CSE use then we perform an unmark CSE operation
//    so that the CSE used counts and weight are updated properly.
//    The only caller for this method is optUnmarkCSEs which is a
//    tree walker visitor function.  When we return false this method
//    returns WALK_SKIP_SUBTREES so that we don't visit the remaining
//    nodes of the CSE def.
//
bool Compiler::optUnmarkCSE(GenTree* tree)
{
    if (!IS_CSE_INDEX(tree->gtCSEnum))
    {
        // If this node isn't a CSE use or def we can safely remove this node.
        //
        return true;
    }

    // make sure it's been initialized
    noway_assert(optCSEweight >= 0);

    // Is this a CSE use?
    if (IS_CSE_USE(tree->gtCSEnum))
    {
        unsigned CSEnum = GET_CSE_INDEX(tree->gtCSEnum);
        CSEdsc*  desc   = optCSEfindDsc(CSEnum);

#ifdef DEBUG
        if (verbose)
        {
            printf("Unmark CSE use #%02d at ", CSEnum);
            printTreeID(tree);
            printf(": %3d -> %3d\n", desc->csdUseCount, desc->csdUseCount - 1);
        }
#endif // DEBUG

        // Perform an unmark CSE operation

        // 1. Reduce the nested CSE's 'use' count

        noway_assert(desc->csdUseCount > 0);

        if (desc->csdUseCount > 0)
        {
            desc->csdUseCount -= 1;

            if (desc->csdUseWtCnt < optCSEweight)
            {
                desc->csdUseWtCnt = 0;
            }
            else
            {
                desc->csdUseWtCnt -= optCSEweight;
            }
        }

        // 2. Unmark the CSE information in the node

        tree->gtCSEnum = NO_CSE;

        // 3. Leave breadcrumbs so we know some dsc was altered

        optCSEunmarks++;

        return true;
    }
    else
    {
        // It is not safe to remove this node, so we will return false
        // and the caller must add this node to the side effect list
        //
        return false;
    }
}

// This functions walks all the node for an given tree
// and return the mask of CSE defs and uses for the tree
//
void Compiler::optCSE_GetMaskData(GenTree* tree, optCSE_MaskData* pMaskData)
{
    class MaskDataWalker : public GenTreeVisitor<MaskDataWalker>
    {
        optCSE_MaskData* m_maskData;

    public:
        enum
        {
            DoPreOrder = true,
        };

        MaskDataWalker(Compiler* comp, optCSE_MaskData* maskData)
            : GenTreeVisitor(comp)
            , m_maskData(maskData)
        {
        }

        fgWalkResult PreOrderVisit(GenTree** use, GenTree* user)
        {
            GenTree* tree = *use;
            if (IS_CSE_INDEX(tree->gtCSEnum))
            {
                unsigned cseIndex = GET_CSE_INDEX(tree->gtCSEnum);
                // Note that we DO NOT use getCSEAvailBit() here, for the CSE_defMask/CSE_useMask
                unsigned cseBit = genCSEnum2bit(cseIndex);
                if (IS_CSE_DEF(tree->gtCSEnum))
                {
                    BitVecOps::AddElemD(m_compiler->cseMaskTraits, m_maskData->CSE_defMask, cseBit);
                }
                else
                {
                    BitVecOps::AddElemD(m_compiler->cseMaskTraits, m_maskData->CSE_useMask, cseBit);
                }
            }
            return fgWalkResult::WALK_CONTINUE;
        }
    };

    pMaskData->CSE_defMask = BitVecOps::MakeEmpty(cseMaskTraits);
    pMaskData->CSE_useMask = BitVecOps::MakeEmpty(cseMaskTraits);
    MaskDataWalker walker(this, pMaskData);
    walker.WalkTree(&tree, nullptr);
}

//------------------------------------------------------------------------
// optCSE_canSwap: Determine if the execution order of two nodes can be swapped.
//
// Arguments:
//    op1 - The first node
//    op2 - The second node
//
// Return Value:
//    Return true iff it safe to swap the execution order of 'op1' and 'op2',
//    considering only the locations of the CSE defs and uses.
//
// Assumptions:
//    'op1' currently occurse before 'op2' in the execution order.
//
bool Compiler::optCSE_canSwap(GenTree* op1, GenTree* op2)
{
    // op1 and op2 must be non-null.
    assert(op1 != nullptr);
    assert(op2 != nullptr);

    bool canSwap = true; // the default result unless proven otherwise.

    // If we haven't setup cseMaskTraits, do it now
    if (cseMaskTraits == nullptr)
    {
        cseMaskTraits = new (getAllocator(CMK_CSE)) BitVecTraits(optCSECandidateCount, this);
    }

    optCSE_MaskData op1MaskData;
    optCSE_MaskData op2MaskData;

    optCSE_GetMaskData(op1, &op1MaskData);
    optCSE_GetMaskData(op2, &op2MaskData);

    // We cannot swap if op1 contains a CSE def that is used by op2
    if (!BitVecOps::IsEmptyIntersection(cseMaskTraits, op1MaskData.CSE_defMask, op2MaskData.CSE_useMask))
    {
        canSwap = false;
    }
    else
    {
        // We also cannot swap if op2 contains a CSE def that is used by op1.
        if (!BitVecOps::IsEmptyIntersection(cseMaskTraits, op2MaskData.CSE_defMask, op1MaskData.CSE_useMask))
        {
            canSwap = false;
        }
    }

    return canSwap;
}

/*****************************************************************************
 *
 *  Compare function passed to jitstd::sort() by CSE_Heuristic::SortCandidates
 */

/* static */
bool Compiler::optCSEcostCmpEx::operator()(const CSEdsc* dsc1, const CSEdsc* dsc2)
{
    GenTree* exp1 = dsc1->csdTreeList.tslTree;
    GenTree* exp2 = dsc2->csdTreeList.tslTree;

    auto expCost1 = exp1->GetCostEx();
    auto expCost2 = exp2->GetCostEx();

    if (expCost2 != expCost1)
    {
        return expCost2 < expCost1;
    }

    // Sort the higher Use Counts toward the top
    if (dsc2->csdUseWtCnt != dsc1->csdUseWtCnt)
    {
        return dsc2->csdUseWtCnt < dsc1->csdUseWtCnt;
    }

    // With the same use count, Sort the lower Def Counts toward the top
    if (dsc1->csdDefWtCnt != dsc2->csdDefWtCnt)
    {
        return dsc1->csdDefWtCnt < dsc2->csdDefWtCnt;
    }

    // In order to ensure that we have a stable sort, we break ties using the csdIndex
    return dsc1->csdIndex < dsc2->csdIndex;
}

//---------------------------------------------------------------------------
// ComputeNumLocals: examine CSE def tree to compute number of locals it
//    uses
//
// Arguments:
//    compiler - compiler instance
//
// Notes:
//    Just looks at the first tree discovered.
//
void CSEdsc::ComputeNumLocals(Compiler* compiler)
{
    // Count the number of distinct locals and the total number of local var nodes in a tree.
    //
    class LocalCountingVisitor final : public GenTreeVisitor<LocalCountingVisitor>
    {
        struct LocalInfo
        {
            unsigned m_lclNum;
            unsigned m_occurrences;
        };
        enum
        {
            MAX_LOCALS = 8
        };
        LocalInfo m_locals[MAX_LOCALS];

    public:
        unsigned short m_count;
        unsigned short m_occurrences;

        enum
        {
            DoPreOrder    = true,
            DoLclVarsOnly = true,
        };

        LocalCountingVisitor(Compiler* compiler)
            : GenTreeVisitor<LocalCountingVisitor>(compiler)
            , m_count(0)
            , m_occurrences(0)
        {
        }

        Compiler::fgWalkResult PreOrderVisit(GenTree** use, GenTree* user)
        {
            GenTree* tree   = *use;
            unsigned lclNum = tree->AsLclVarCommon()->GetLclNum();

            m_occurrences++;
            for (unsigned i = 0; i < m_count; i++)
            {
                if (m_locals[i].m_lclNum == lclNum)
                {
                    m_locals[i].m_occurrences++;
                    return Compiler::fgWalkResult::WALK_CONTINUE;
                }
            }

            if (m_count >= MAX_LOCALS)
            {
                return Compiler::fgWalkResult::WALK_ABORT;
            }

            m_locals[m_count].m_lclNum      = lclNum;
            m_locals[m_count].m_occurrences = 1;
            m_count++;

            return Compiler::fgWalkResult::WALK_CONTINUE;
        }
    };

    LocalCountingVisitor lcv(compiler);
    lcv.WalkTree(&csdTreeList.tslTree, nullptr);

    numDistinctLocals   = lcv.m_count;
    numLocalOccurrences = lcv.m_occurrences;
}

/*****************************************************************************
 *
 *  Initialize the Value Number CSE tracking logic.
 */

void Compiler::optValnumCSE_Init()
{
#ifdef DEBUG
    optCSEtab = nullptr;
#endif

    // This gets set in optValnumCSE_InitDataFlow
    cseLivenessTraits = nullptr;

    // Initialize when used by optCSE_canSwap()
    cseMaskTraits = nullptr;

    // Allocate and clear the hash bucket table
    optCSEhash = new (this, CMK_CSE) CSEdsc*[s_optCSEhashSizeInitial]();

    optCSEhashSize                 = s_optCSEhashSizeInitial;
    optCSEhashMaxCountBeforeResize = optCSEhashSize * s_optCSEhashBucketSize;
    optCSEhashCount                = 0;

    optCSECandidateCount = 0;
    optDoCSE             = false; // Stays false until we find duplicate CSE tree
}

unsigned optCSEKeyToHashIndex(size_t key, size_t optCSEhashSize)
{
    unsigned hash;

    hash = (unsigned)key;
#ifdef TARGET_64BIT
    hash ^= (unsigned)(key >> 32);
#endif
    hash *= (unsigned)(optCSEhashSize + 1);
    hash >>= 7;

    return hash % optCSEhashSize;
}

//---------------------------------------------------------------------------
// optValnumCSE_Index:
//               - Returns the CSE index to use for this tree,
//                 or zero if this expression is not currently a CSE.
//
// Arguments:
//    tree       - The current candidate CSE expression
//    stmt       - The current statement that contains tree
//
//
// Notes:   We build a hash table that contains all of the expressions that
//          are presented to this method.  Whenever we see a duplicate expression
//          we have a CSE candidate.  If it is the first time seeing the duplicate
//          we allocate a new CSE index. If we have already allocated a CSE index
//          we return that index.  There currently is a limit on the number of CSEs
//          that we can have of MAX_CSE_CNT (64)
//
unsigned Compiler::optValnumCSE_Index(GenTree* tree, Statement* stmt)
{
    size_t     key;
    unsigned   hval;
    CSEdsc*    hashDsc;
    const bool enableSharedConstCSE = optSharedConstantCSEEnabled();
    bool       isSharedConst        = false;

    // We use the liberal Value numbers when building the set of CSE
    ValueNum vnLib     = tree->GetVN(VNK_Liberal);
    ValueNum vnLibNorm = vnStore->VNNormalValue(vnLib);

    // We use the normal value number because we want the CSE candidate to
    // represent all expressions that produce the same normal value number.
    // We will handle the case where we have different exception sets when
    // promoting the candidates.
    //
    // We do this because a GT_IND will usually have a NullPtrExc entry in its
    // exc set, but we may have cleared the GTF_EXCEPT flag and if so, it won't
    // have an NullPtrExc, or we may have assigned the value of an GT_IND
    // into a LCL_VAR and then read it back later.
    //
    // When we are promoting the CSE candidates we ensure that any CSE
    // uses that we promote have an exc set that is the same as the CSE defs
    // or have an empty set.  And that all of the CSE defs produced the required
    // set of exceptions for the CSE uses.
    //

    // We assign either vnLib or vnLibNorm as the hash key
    //
    // The only exception to using the normal value is for the GT_COMMA nodes.
    // Here we check to see if we have a GT_COMMA with a different value number
    // than the one from its op2.  For this case we want to create two different
    // CSE candidates. This allows us to CSE the GT_COMMA separately from its value.
    //
    // Even this exception has an exception: for struct typed GT_COMMAs we
    // cannot allow the comma and op2 to be separate candidates as, if we
    // decide to CSE both the comma and its op2, then creating the store with
    // the comma will sink it into the op2, potentially breaking the op2 CSE
    // definition if it itself is another comma. This restriction is related to
    // the fact that we do not have af first class representation for struct
    // temporaries in our IR.
    //
    if (tree->OperIs(GT_COMMA) && !varTypeIsStruct(tree))
    {
        // op2 is the value produced by a GT_COMMA
        GenTree* op2      = tree->AsOp()->gtOp2;
        ValueNum vnOp2Lib = op2->GetVN(VNK_Liberal);

        // If the value number for op2 and tree are different, then some new
        // exceptions were produced by op1. For that case we will NOT use the
        // normal value. This allows us to CSE commas with an op1 that is
        // an BOUNDS_CHECK.
        //
        if (vnOp2Lib != vnLib)
        {
            key = vnLib; // include the exc set in the hash key
        }
        else
        {
            key = vnLibNorm;
        }

        // If we didn't do the above we would have op1 as the CSE def
        // and the parent comma as the CSE use (but with a different exc set)
        // This would prevent us from making any CSE with the comma
        //
        assert(vnLibNorm == vnStore->VNNormalValue(vnOp2Lib));
    }
    else if (enableSharedConstCSE && tree->IsIntegralConst())
    {
        assert(vnStore->IsVNConstant(vnLibNorm));

        // We don't share small offset constants when they require a reloc
        // Also, we don't share non-null const gc handles
        //
        if (!tree->AsIntConCommon()->ImmedValNeedsReloc(this) && (tree->IsIntegralConst(0) || !varTypeIsGC(tree)))
        {
            // Here we make constants that have the same upper bits use the same key
            //
            // We create a key that encodes just the upper bits of the constant by
            // shifting out some of the low bits, (12 or 16 bits)
            //
            // This is the only case where the hash key is not a ValueNumber
            //
            size_t constVal = vnStore->CoercedConstantValue<size_t>(vnLibNorm);
            key             = Encode_Shared_Const_CSE_Value(constVal);
            isSharedConst   = true;
        }
        else
        {
            // Use the vnLibNorm value as the key
            key = vnLibNorm;
        }
    }
    else // Not a primitive GT_COMMA or a GT_CNS_INT
    {
        key = vnLibNorm;
    }

    // Make sure that the result of Is_Shared_Const_CSE(key) matches isSharedConst.
    // Note that when isSharedConst is true then we require that the TARGET_SIGN_BIT is set in the key
    // and otherwise we require that we never create a ValueNumber with the TARGET_SIGN_BIT set.
    //
    assert(isSharedConst == Is_Shared_Const_CSE(key));

    // Compute the hash value for the expression

    hval = optCSEKeyToHashIndex(key, optCSEhashSize);

    /* Look for a matching index in the hash table */

    bool newCSE = false;

    for (hashDsc = optCSEhash[hval]; hashDsc; hashDsc = hashDsc->csdNextInBucket)
    {
        if (hashDsc->csdHashKey != key)
        {
            continue;
        }

        assert(hashDsc->csdTreeList.tslTree != nullptr);

        // Check for mismatched types on GT_CNS_INT nodes
        if (tree->OperIs(GT_CNS_INT) && (tree->TypeGet() != hashDsc->csdTreeList.tslTree->TypeGet()))
        {
            continue;
        }

        // Have we started the list of matching nodes?

        if (hashDsc->csdTreeList.tslNext == nullptr)
        {
            // This is the second time we see this value. Handle cases
            // where the first value dominates the second one and we can
            // already prove that the first one is _not_ going to be a
            // valid def for the second one, due to the second one having
            // more exceptions. This happens for example in code like
            // CASTCLASS(x, y) where the "CASTCLASS" just adds exceptions
            // on top of "x". In those cases it is always better to let the
            // second value be the def.
            // It also happens for GT_COMMA, but that one is special cased
            // above; this handling is a less special-casey version of the
            // GT_COMMA handling above. However, it is quite limited since
            // it only handles the def/use being in the same block.
            if (compCurBB == hashDsc->csdTreeList.tslBlock)
            {
                GenTree* prevTree  = hashDsc->csdTreeList.tslTree;
                ValueNum prevVnLib = prevTree->GetVN(VNK_Liberal);
                if (prevVnLib != vnLib)
                {
                    ValueNum prevExceptionSet = vnStore->VNExceptionSet(prevVnLib);
                    ValueNum curExceptionSet  = vnStore->VNExceptionSet(vnLib);
                    // The first value remains a valid def for the second if evaluating it already
                    // rules out the extra exceptions.
                    if ((prevExceptionSet != curExceptionSet) &&
                        vnStore->VNExcIsSubset(curExceptionSet, prevExceptionSet) &&
                        !vnStore->VNExcIsSubset(vnStore->VNExcSetUnion(prevExceptionSet,
                                                                       optValnumCSE_ImpliedExcSet(prevTree)),
                                                curExceptionSet))
                    {
                        JITDUMP("Skipping CSE candidate for tree [%06u]; tree [%06u] is a better candidate with "
                                "more exceptions\n",
                                prevTree->gtTreeID, tree->gtTreeID);
                        prevTree->gtCSEnum           = 0;
                        hashDsc->csdTreeList.tslStmt = stmt;
                        hashDsc->csdTreeList.tslTree = tree;
                        tree->gtCSEnum               = (signed char)hashDsc->csdIndex;
                        return hashDsc->csdIndex;
                    }
                }
            }

            hashDsc->csdIsSharedConst = isSharedConst;
        }

        // Availability only needs the exceptions that defs rule out when occurrences
        // differ in their exception sets.
        if (!hashDsc->csdMixedExcSets && (vnStore->VNExceptionSet(vnLib) !=
                                          vnStore->VNExceptionSet(hashDsc->csdTreeList.tslTree->GetVN(VNK_Liberal))))
        {
            hashDsc->csdMixedExcSets = true;
        }

        // Append this expression to the end of the list

        treeStmtLst* newElem = new (this, CMK_TreeStatementList) treeStmtLst;

        newElem->tslTree  = tree;
        newElem->tslStmt  = stmt;
        newElem->tslBlock = compCurBB;
        newElem->tslNext  = nullptr;

        hashDsc->csdTreeLast->tslNext = newElem;
        hashDsc->csdTreeLast          = newElem;

        optDoCSE = true; // Found a duplicate CSE tree

        /* Have we assigned a CSE index? */
        if (hashDsc->csdIndex == 0)
        {
            newCSE = true;
            break;
        }

        assert(FitsIn<signed char>(hashDsc->csdIndex));
        tree->gtCSEnum = ((signed char)hashDsc->csdIndex);
        return hashDsc->csdIndex;
    }

    if (!newCSE)
    {
        /* Not found, create a new entry (unless we have too many already) */

        if (optCSECandidateCount < MAX_CSE_CNT)
        {
            if (optCSEhashCount == optCSEhashMaxCountBeforeResize)
            {
                size_t   newOptCSEhashSize = optCSEhashSize * s_optCSEhashGrowthFactor;
                CSEdsc** newOptCSEhash     = new (this, CMK_CSE) CSEdsc*[newOptCSEhashSize]();

                // Iterate through each existing entry, moving to the new table
                CSEdsc** ptr;
                CSEdsc*  dsc;
                size_t   cnt;
                for (cnt = optCSEhashSize, ptr = optCSEhash; cnt; cnt--, ptr++)
                {
                    for (dsc = *ptr; dsc;)
                    {
                        CSEdsc* nextDsc = dsc->csdNextInBucket;

                        size_t newHval = optCSEKeyToHashIndex(dsc->csdHashKey, newOptCSEhashSize);

                        // Move CSEdsc to bucket in enlarged table
                        dsc->csdNextInBucket   = newOptCSEhash[newHval];
                        newOptCSEhash[newHval] = dsc;

                        dsc = nextDsc;
                    }
                }

                hval                           = optCSEKeyToHashIndex(key, newOptCSEhashSize);
                optCSEhash                     = newOptCSEhash;
                optCSEhashSize                 = newOptCSEhashSize;
                optCSEhashMaxCountBeforeResize = optCSEhashMaxCountBeforeResize * s_optCSEhashGrowthFactor;
            }

            ++optCSEhashCount;
            hashDsc = new (this, CMK_CSE) CSEdsc;

            hashDsc->csdHashKey        = key;
            hashDsc->csdConstDefValue  = 0;
            hashDsc->csdConstDefVN     = vnStore->VNForNull(); // uninit value
            hashDsc->csdIndex          = 0;
            hashDsc->csdIsSharedConst  = false;
            hashDsc->csdMixedExcSets   = false;
            hashDsc->csdCallUseWtCnt   = 0;
            hashDsc->csdLiveAcrossCall = false;
            hashDsc->csdDefCount       = 0;
            hashDsc->csdUseCount       = 0;
            hashDsc->csdDefWtCnt       = 0;
            hashDsc->csdUseWtCnt       = 0;
            hashDsc->defExcSetPromise  = vnStore->VNForEmptyExcSet();
            hashDsc->defExcSetCurrent  = vnStore->VNForNull(); // uninit value

            hashDsc->csdTreeList.tslTree  = tree;
            hashDsc->csdTreeList.tslStmt  = stmt;
            hashDsc->csdTreeList.tslBlock = compCurBB;
            hashDsc->csdTreeList.tslNext  = nullptr;

            hashDsc->csdTreeLast = &hashDsc->csdTreeList;

            /* Append the entry to the hash bucket */

            hashDsc->csdNextInBucket = optCSEhash[hval];
            optCSEhash[hval]         = hashDsc;
        }
#ifdef DEBUG
        else
        {
            JITDUMP("CSE budget exhausted: untracked occurrence [%06u] in " FMT_BB ", key %zx, cost %u, weight %f\n",
                    dspTreeID(tree), compCurBB->bbNum, key, tree->GetCostEx(), compCurBB->getBBWeight(this));
        }
#endif
        return 0;
    }
    else // newCSE is true
    {
        /* We get here only after finding a matching CSE */

        /* Create a new CSE (unless we have the maximum already) */

        if (optCSECandidateCount == MAX_CSE_CNT)
        {
            Metrics.CseDeniedCount++;
#ifdef DEBUG
            if (verbose)
            {
                printf("CSE budget exhausted: repeated occurrence [%06u] in " FMT_BB
                       ", key %zx, cost %u, weight %f; no candidate slot:\n",
                       dspTreeID(tree), compCurBB->bbNum, key, tree->GetCostEx(), compCurBB->getBBWeight(this));
                gtDispTree(tree);
            }
#endif // DEBUG
            return 0;
        }

        static_assert((signed char)MAX_CSE_CNT == MAX_CSE_CNT);

        unsigned CSEindex = ++optCSECandidateCount;

        /* Record the new CSE index in the hashDsc */
        hashDsc->csdIndex = CSEindex;

        /* Update the gtCSEnum field in the original tree */
        noway_assert(hashDsc->csdTreeList.tslTree->gtCSEnum == 0);
        assert(FitsIn<signed char>(CSEindex));

        hashDsc->csdTreeList.tslTree->gtCSEnum = ((signed char)CSEindex);
        noway_assert(((unsigned)hashDsc->csdTreeList.tslTree->gtCSEnum) == CSEindex);

        tree->gtCSEnum = ((signed char)CSEindex);

        // Compute local info
        hashDsc->ComputeNumLocals(this);

#ifdef DEBUG
        if (verbose)
        {
            printf("\nCandidate " FMT_CSE ", key=", CSEindex);
            if (!Compiler::Is_Shared_Const_CSE(key))
            {
                vnPrint((unsigned)key, 0);
            }
            else
            {
                size_t kVal = Compiler::Decode_Shared_Const_CSE_Value(key);
                printf("K_%zx", (size_t)dspPtr(kVal));
            }

            printf(" in " FMT_BB ", [cost=%2u, size=%2u]: \n", compCurBB->bbNum, tree->GetCostEx(), tree->GetCostSz());
            gtDispTree(tree);
        }
#endif // DEBUG

        return CSEindex;
    }
}

//------------------------------------------------------------------------
// optValnumCSE_Locate: Locate CSE candidates and assign them indices.
//
// Arguments:
//    heuristic to consult in assessing candidates
//
// Returns:
//    true if there are any CSE candidates, false otherwise
//
bool Compiler::optValnumCSE_Locate(CSE_HeuristicCommon* heuristic)
{
    for (BasicBlock* const block : Blocks())
    {
        /* Make the block publicly available */
        compCurBB = block;
        // With JitOptRepeat, an earlier CSE pass may have replaced the block's only helper call with a temp.
        block->RemoveFlags(BBF_HAS_CALL);

        /* Walk the statement trees in this basic block */
        for (Statement* const stmt : block->NonPhiStatements())
        {
            const bool isReturn = stmt->GetRootNode()->OperIs(GT_RETURN);

            /* We walk the tree in the forwards direction (bottom up) */
            bool stmtHasArrLenCandidate = false;
            for (GenTree* const tree : stmt->TreeList())
            {
                if (tree->IsCall())
                {
                    block->SetFlags(BBF_HAS_CALL);
                }

                if (!heuristic->ConsiderTree(tree, isReturn))
                {
                    continue;
                }

                /* Assign an index to this expression */

                unsigned CSEindex = optValnumCSE_Index(tree, stmt);

                if (CSEindex != 0)
                {
                    noway_assert(((unsigned)tree->gtCSEnum) == CSEindex);
                }

                if (IS_CSE_INDEX(CSEindex) && tree->OperIsArrLength())
                {
                    stmtHasArrLenCandidate = true;
                }
            }
        }
    }

    /* We're done if there were no interesting expressions */

    if (!optDoCSE)
    {
        return false;
    }

    /* We're finished building the expression lookup table */

    optCSEstop();

#ifdef TARGET_XARCH
    optValnumCSE_ScreenMemoryUpdates();
#endif

    return true;
}

#ifdef TARGET_XARCH
//------------------------------------------------------------------------
// GetMemoryUpdateOp: Is this load the source of an in-place memory update?
//
// Arguments:
//    load - The GT_IND to check
//
// Return Value:
//    The operator, if the load feeds one that has a memory-operand form
//    (e.g. "add [mem], reg") whose result is stored back to the same address;
//    otherwise nullptr.
//
static GenTree* GetMemoryUpdateOp(GenTree* load)
{
    if (!load->OperIs(GT_IND) || !varTypeIsIntegral(load))
    {
        return nullptr;
    }

    GenTree* op    = load->gtGetParent(nullptr);
    GenTree* store = (op != nullptr) ? op->gtGetParent(nullptr) : nullptr;
    if ((store == nullptr) || !store->OperIs(GT_STOREIND) || (store->AsStoreInd()->Data() != op))
    {
        return nullptr;
    }

    if (op->gtOverflowEx())
    {
        return nullptr;
    }

    if (!op->OperIs(GT_NOT, GT_NEG) &&
        (!op->OperIsBinary() || !op->OperIsRMWMemOp() || ((op->gtGetOp1() != load) && !op->OperIsCommutative())))
    {
        return nullptr;
    }

    // Match the address the way lowering does.
    return GenTree::Compare(store->AsStoreInd()->Addr(), load->AsIndir()->Addr()) ? op : nullptr;
}

//------------------------------------------------------------------------
// optValnumCSE_ScreenMemoryUpdates: Remove CSE occurrences that would block
//    an in-place memory update.
//
// Notes:
//    Replacing (or defining) the load in "*p = *p op x" with a CSE temp keeps
//    its value in a register, which prevents lowering from using the
//    memory-operand form of 'op'. Such loads are removed from their candidates
//    after the candidates are located, so the remaining occurrences can still
//    be CSE'd.
//
//    Initially all such loads are disqualified. A load is then reinstated if
//    'op' is itself a CSE candidate whose occurrences include another
//    still-qualified one besides 'op': the result of 'op' may have other uses,
//    so lowering might not be able to use the memory-operand form anyway.
//    A load can itself be an occurrence of another load's 'op' (as in
//    "*p &= a; *p |= b;"), so reinstating one load can reinstate others; this
//    is repeated until no further loads are reinstated.
//
void Compiler::optValnumCSE_ScreenMemoryUpdates()
{
    struct MemoryUpdate
    {
        GenTree* load;
        GenTree* op;
        int      cseIndex;
    };

    ArrayStack<MemoryUpdate> updates(getAllocator(CMK_CSE));

    for (unsigned inx = 0; inx < optCSECandidateCount; inx++)
    {
        for (treeStmtLst* lst = &optCSEtab[inx]->csdTreeList; lst != nullptr; lst = lst->tslNext)
        {
            GenTree* const tree = lst->tslTree;
            GenTree* const op   = GetMemoryUpdateOp(tree);
            if (op != nullptr)
            {
                updates.Push({tree, op, tree->gtCSEnum});
                tree->gtCSEnum = NO_CSE;
            }
        }
    }

    bool changed = !updates.Empty();
    while (changed)
    {
        changed = false;
        for (const MemoryUpdate& update : updates.BottomUpOrder())
        {
            if (IS_CSE_INDEX(update.load->gtCSEnum) || !IS_CSE_INDEX(update.op->gtCSEnum))
            {
                continue;
            }

            for (treeStmtLst* lst = &optCSEfindDsc(GET_CSE_INDEX(update.op->gtCSEnum))->csdTreeList; lst != nullptr;
                 lst              = lst->tslNext)
            {
                if ((lst->tslTree != update.op) && IS_CSE_INDEX(lst->tslTree->gtCSEnum))
                {
                    update.load->gtCSEnum = (signed char)update.cseIndex;
                    changed               = true;
                    break;
                }
            }
        }
    }

#ifdef DEBUG
    for (const MemoryUpdate& update : updates.BottomUpOrder())
    {
        if (!IS_CSE_INDEX(update.load->gtCSEnum))
        {
            JITDUMP("Removed " FMT_CSE " occurrence [%06u]: source of an in-place memory update\n", update.cseIndex,
                    dspTreeID(update.load));
        }
    }
#endif
}
#endif // TARGET_XARCH

/*****************************************************************************
 *
 *  Compute each blocks bbCseGen
 *  This is the bitset that represents the CSEs that are generated within the block
 *  Also initialize bbCseIn, bbCseOut and bbCseGen sets for all blocks
 */
void Compiler::optValnumCSE_InitDataFlow()
{
    // BitVec trait information for computing CSE availability using the CSE_DataFlow algorithm.
    // Two bits are allocated per CSE candidate to compute CSE availability
    // plus an extra bit to handle the initial unvisited case.
    // (See CSE_DataFlow::EndMerge for an explanation of why this is necessary)
    //
    // The two bits per CSE candidate have the following meanings:
    //     11 - The CSE is available, and is also available when considering calls as killing availability.
    //     10 - The CSE is available, but is not available when considering calls as killing availability.
    //     00 - The CSE is not available
    //     01 - An illegal combination
    //
    const unsigned bitCount = (optCSECandidateCount * 2) + 1;

    // Init traits and cseCallKillsMask bitvectors.
    cseLivenessTraits = new (getAllocator(CMK_CSE)) BitVecTraits(bitCount, this);
    cseCallKillsMask  = BitVecOps::MakeEmpty(cseLivenessTraits);
    for (unsigned inx = 1; inx <= optCSECandidateCount; inx++)
    {
        unsigned cseAvailBit = getCSEAvailBit(inx);

        // a one preserves availability and a zero kills the availability
        // we generate this kind of bit pattern:  101010101010
        //
        BitVecOps::AddElemD(cseLivenessTraits, cseCallKillsMask, cseAvailBit);
    }

    for (BasicBlock* const block : Blocks())
    {
        /* Initialize the blocks's bbCseIn set */

        bool init_to_zero = false;

        if (block == fgFirstBB)
        {
            /* Clear bbCseIn for the entry block */
            init_to_zero = true;
        }
#if !CSE_INTO_HANDLERS
        else
        {
            if (bbIsHandlerBeg(block))
            {
                /* Clear everything on entry to filters or handlers */
                init_to_zero = true;
            }
        }
#endif
        if (init_to_zero)
        {
            /* Initialize to {ZERO} prior to dataflow */
            block->bbCseIn = BitVecOps::MakeEmpty(cseLivenessTraits);
        }
        else
        {
            /* Initialize to {ALL} prior to dataflow */
            block->bbCseIn = BitVecOps::MakeFull(cseLivenessTraits);
        }

        block->bbCseOut = BitVecOps::MakeFull(cseLivenessTraits);

        /* Initialize to {ZERO} prior to locating the CSE candidates */
        block->bbCseGen = BitVecOps::MakeEmpty(cseLivenessTraits);
    }

    // We walk the set of CSE candidates and set the bit corresponding to the CSEindex
    // in the block's bbCseGen bitset
    //
    for (unsigned inx = 0; inx < optCSECandidateCount; inx++)
    {
        CSEdsc*      dsc      = optCSEtab[inx];
        unsigned     CSEindex = dsc->csdIndex;
        treeStmtLst* lst      = &dsc->csdTreeList;
        noway_assert(lst);

        while (lst != nullptr)
        {
            // Some occurrences may have been dropped because they are part of an
            // in-place memory update (see optValnumCSE_ScreenMemoryUpdates).
            if (!IS_CSE_INDEX(lst->tslTree->gtCSEnum))
            {
                lst = lst->tslNext;
                continue;
            }

            BasicBlock* block                = lst->tslBlock;
            unsigned    cseAvailBit          = getCSEAvailBit(CSEindex);
            unsigned    cseAvailCrossCallBit = getCSEAvailCrossCallBit(CSEindex);

            // This CSE is generated in 'block', we always set the cseAvailBit
            // If this block does not contain a call, we also set cseAvailCrossCallBit
            //
            // If we have a call in this block then in the loop below we walk the trees
            // backwards to find any CSEs that are generated after the last call in the block.
            //
            BitVecOps::AddElemD(cseLivenessTraits, block->bbCseGen, cseAvailBit);
            if (!block->HasFlag(BBF_HAS_CALL))
            {
                BitVecOps::AddElemD(cseLivenessTraits, block->bbCseGen, cseAvailCrossCallBit);
            }
            lst = lst->tslNext;
        }
    }

    if (compIsAsync())
    {
        optValnumCSE_SetUpAsyncByrefKills();
    }

    for (BasicBlock* const block : Blocks())
    {
        // If the block doesn't contains a call then skip it...
        //
        if (!block->HasFlag(BBF_HAS_CALL))
        {
            continue;
        }

        // We only need to examine blocks that generate CSEs
        //
        if (BitVecOps::IsEmpty(cseLivenessTraits, block->bbCseGen))
        {
            continue;
        }

        // If the block contains a call and generates CSEs, we may need to update
        // the bbCseGen set as we may generate some CSEs after the last call in the block.
        //
        // We walk the statements in this basic block starting at the end and walking backwards,
        // until we reach the first call
        //
        Statement* stmt      = block->lastStmt();
        bool       foundCall = false;
        while (!foundCall)
        {
            // Also walk the tree in the backwards direction (bottom up)
            // looking for CSE's and updating block->bbCseGen
            // When we reach a call node, we can exit the for loop
            //
            for (GenTree* tree = stmt->GetRootNode(); tree != nullptr; tree = tree->gtPrev)
            {
                if (IS_CSE_INDEX(tree->gtCSEnum))
                {
                    unsigned CSEnum               = GET_CSE_INDEX(tree->gtCSEnum);
                    unsigned cseAvailCrossCallBit = getCSEAvailCrossCallBit(CSEnum);
                    BitVecOps::AddElemD(cseLivenessTraits, block->bbCseGen, cseAvailCrossCallBit);
                }
                if (tree->OperIs(GT_CALL))
                {
                    // Any cse's that we haven't placed in the block->bbCseGen set
                    // aren't currently alive (using cseAvailCrossCallBit)
                    //
                    foundCall = true;
                    break;
                }
            }
            // The JIT can sometimes remove the only call in the block
            if (stmt == block->firstStmt())
            {
                break;
            }
            stmt = stmt->GetPrevStmt();
        }
    }

#ifdef DEBUG
    // Dump out the bbCseGen information that we just created
    //
    if (verbose)
    {
        bool headerPrinted = false;
        for (BasicBlock* const block : Blocks())
        {
            if (!BitVecOps::IsEmpty(cseLivenessTraits, block->bbCseGen))
            {
                if (!headerPrinted)
                {
                    printf("\nBlocks that generate CSE def/uses\n");
                    headerPrinted = true;
                }
                printf(FMT_BB " cseGen = ", block->bbNum);
                optPrintCSEDataFlowSet(block->bbCseGen);
                printf("\n");
            }
        }
    }

#endif // DEBUG
}

//---------------------------------------------------------------------------
// optValnumCSE_SetUpAsyncByrefKills:
//   Compute kills because of async calls requiring byrefs not to be live
//   across them.
//
void Compiler::optValnumCSE_SetUpAsyncByrefKills()
{
    bool anyAsyncKills = false;
    cseAsyncKillsMask  = BitVecOps::MakeFull(cseLivenessTraits);
    for (unsigned inx = 1; inx <= optCSECandidateCount; inx++)
    {
        CSEdsc* dsc = optCSEtab[inx - 1];
        assert(dsc->csdIndex == inx);
        bool isByRef = false;
        if (dsc->csdTreeList.tslTree->TypeIs(TYP_BYREF))
        {
            isByRef = true;
        }
        else if (dsc->csdTreeList.tslTree->TypeIs(TYP_STRUCT))
        {
            ClassLayout* layout = dsc->csdTreeList.tslTree->GetLayout(this);
            isByRef             = layout->HasGCByRef();
        }

        if (isByRef)
        {
            // We generate a bit pattern like: 1111111100111100 where there
            // are 0s only for the byref CSEs.
            BitVecOps::RemoveElemD(cseLivenessTraits, cseAsyncKillsMask, getCSEAvailBit(inx));
            BitVecOps::RemoveElemD(cseLivenessTraits, cseAsyncKillsMask, getCSEAvailCrossCallBit(inx));
            anyAsyncKills = true;
        }
    }

    if (!anyAsyncKills)
    {
        return;
    }

    for (BasicBlock* block : Blocks())
    {
        Statement* asyncCallStmt = nullptr;
        GenTree*   asyncCall     = nullptr;
        // Find last async call in block
        Statement* stmt = block->lastStmt();
        if (stmt == nullptr)
        {
            continue;
        }

        while (asyncCall == nullptr)
        {
            if ((stmt->GetRootNode()->gtFlags & GTF_CALL) != 0)
            {
                for (GenTree* tree = stmt->GetRootNode(); tree != nullptr; tree = tree->gtPrev)
                {
                    if (tree->IsCall() && tree->AsCall()->IsAsync())
                    {
                        asyncCallStmt = stmt;
                        asyncCall     = tree;
                        break;
                    }
                }
            }

            if (stmt == block->firstStmt())
                break;

            stmt = stmt->GetPrevStmt();
        }

        if (asyncCall == nullptr)
        {
            continue;
        }

        // This block has a suspension point. Make all BYREF CSEs unavailable.
        BitVecOps::IntersectionD(cseLivenessTraits, block->bbCseGen, cseAsyncKillsMask);
        BitVecOps::IntersectionD(cseLivenessTraits, block->bbCseOut, cseAsyncKillsMask);

        // Now make all byref CSEs after the suspension point available.
        Statement* curStmt = asyncCallStmt;
        GenTree*   curTree = asyncCall;
        while (true)
        {
            do
            {
                if (IS_CSE_INDEX(curTree->gtCSEnum))
                {
                    unsigned CSEnum = GET_CSE_INDEX(curTree->gtCSEnum);
                    BitVecOps::AddElemD(cseLivenessTraits, block->bbCseGen, getCSEAvailBit(CSEnum));
                    BitVecOps::AddElemD(cseLivenessTraits, block->bbCseOut, getCSEAvailBit(CSEnum));
                }

                curTree = curTree->gtNext;
            } while (curTree != nullptr);

            curStmt = curStmt->GetNextStmt();
            if (curStmt == nullptr)
                break;

            curTree = curStmt->GetTreeList();
        }
    }
}

/*****************************************************************************
 *
 * CSE Dataflow, so that all helper methods for dataflow are in a single place
 *
 */
class CSE_DataFlow
{
    Compiler* m_compiler;
    EXPSET_TP m_preMergeOut;

public:
    CSE_DataFlow(Compiler* pCompiler)
        : m_compiler(pCompiler)
        , m_preMergeOut(BitVecOps::UninitVal())
    {
    }

    // At the start of the merge function of the dataflow equations, initialize premerge state (to detect changes.)
    void StartMerge(BasicBlock* block)
    {
        // Record the initial value of block->bbCseOut in m_preMergeOut.
        // It is used in EndMerge() to control the termination of the DataFlow algorithm.
        // Note that the first time we visit a block, the value of bbCseOut is MakeFull()
        //
        BitVecOps::Assign(m_compiler->cseLivenessTraits, m_preMergeOut, block->bbCseOut);

#if 0
#ifdef DEBUG
        if (m_compiler->verbose)
        {
            printf("StartMerge " FMT_BB "\n", block->bbNum);
            printf("  :: cseOut    = %s\n", genES2str(m_compiler->cseLivenessTraits, block->bbCseOut));
        }
#endif // DEBUG
#endif // 0
    }

    // Merge: perform the merging of each of the predecessor's liveness values (since this is a forward analysis)
    void Merge(BasicBlock* block, BasicBlock* predBlock, unsigned dupCount)
    {
#if 0
#ifdef DEBUG
        if (m_compiler->verbose)
        {
            printf("Merge " FMT_BB " and " FMT_BB "\n", block->bbNum, predBlock->bbNum);
            printf("  :: cseIn     = %s\n", genES2str(m_compiler->cseLivenessTraits, block->bbCseIn));
            printf("  :: cseOut    = %s\n", genES2str(m_compiler->cseLivenessTraits, block->bbCseOut));
        }
#endif // DEBUG
#endif // 0

        BitVecOps::IntersectionD(m_compiler->cseLivenessTraits, block->bbCseIn, predBlock->bbCseOut);

#if 0
#ifdef DEBUG
        if (m_compiler->verbose)
        {
            printf("  => cseIn     = %s\n", genES2str(m_compiler->cseLivenessTraits, block->bbCseIn));
        }
#endif // DEBUG
#endif // 0
    }

    //------------------------------------------------------------------------
    // MergeHandler: Merge CSE values into the first exception handler/filter block.
    //
    // Arguments:
    //   block         - the block that is the start of a handler or filter;
    //   firstTryBlock - the first block of the try for "block" handler;
    //   lastTryBlock  - the last block of the try for "block" handler;.
    //
    // Notes:
    //   We can jump to the handler from any instruction in the try region.
    //   It means we can propagate only CSE that are valid for the whole try region.
    void MergeHandler(BasicBlock* block, BasicBlock* firstTryBlock, BasicBlock* lastTryBlock)
    {
        // TODO CQ: add CSE for handler blocks, CSE_INTO_HANDLERS should be defined.
    }

    // At the end of the merge store results of the dataflow equations, in a postmerge state.
    // We also handle the case where calls conditionally kill CSE availability.
    //
    bool EndMerge(BasicBlock* block)
    {
        // If this block is marked BBF_NO_CSE_IN (because of RBO), kill all CSEs.
        //
        if (block->HasFlag(BBF_NO_CSE_IN))
        {
            BitVecOps::ClearD(m_compiler->cseLivenessTraits, block->bbCseIn);
        }

        // We can skip the calls kill step when our block doesn't have a callsite
        // or we don't have any available CSEs in our bbCseIn
        //
        if (!block->HasFlag(BBF_HAS_CALL) || BitVecOps::IsEmpty(m_compiler->cseLivenessTraits, block->bbCseIn))
        {
            // No callsite in 'block' or 'block->bbCseIn was empty, so we can use bbCseIn directly
            //
            BitVecOps::DataFlowD(m_compiler->cseLivenessTraits, block->bbCseOut, block->bbCseGen, block->bbCseIn);
        }
        else
        {
            // We will create a temporary BitVec to pass to DataFlowD()
            //
            EXPSET_TP cseIn_withCallsKill = BitVecOps::UninitVal();

            // cseIn_withCallsKill is set to (bbCseIn AND cseCallKillsMask)
            //
            BitVecOps::Assign(m_compiler->cseLivenessTraits, cseIn_withCallsKill, block->bbCseIn);
            BitVecOps::IntersectionD(m_compiler->cseLivenessTraits, cseIn_withCallsKill, m_compiler->cseCallKillsMask);

            // Call DataFlowD with the modified BitVec: (bbCseIn AND cseCallKillsMask)
            //
            BitVecOps::DataFlowD(m_compiler->cseLivenessTraits, block->bbCseOut, block->bbCseGen, cseIn_withCallsKill);
        }

        // The bool 'notDone' is our terminating condition.
        // If it is 'true' then the initial value of m_preMergeOut was different than the final value that
        // we computed for bbCseOut.  When it is true we will visit every the successor of 'block'
        //
        // This is also why we need to allocate an extra bit in our cseLivenessTraits BitVecs.
        // We always need to visit our successor blocks once, thus we require that the first time
        // we visit a block we have a bit set in m_preMergeOut that won't be set when we compute
        // the new value of bbCseOut.
        //
        bool notDone = !BitVecOps::Equal(m_compiler->cseLivenessTraits, block->bbCseOut, m_preMergeOut);

#if 0
#ifdef DEBUG
        if (m_compiler->verbose)
        {
            printf("EndMerge " FMT_BB "\n", block->bbNum);
            printf("  :: cseIn     = %s\n", genES2str(m_compiler->cseLivenessTraits, block->bbCseIn));
            if (block->HasFlag(BBC_HAS_CALL) &&
                !BitVecOps::IsEmpty(m_compiler->cseLivenessTraits, block->bbCseIn))
            {
                printf("  -- cseKill   = %s\n", genES2str(m_compiler->cseLivenessTraits, m_compiler->cseCallKillsMask));
            }
            printf("  :: cseGen    = %s\n", genES2str(m_compiler->cseLivenessTraits, block->bbCseGen));
            printf("  => cseOut    = %s\n", genES2str(m_compiler->cseLivenessTraits, block->bbCseOut));
            printf("  != preMerge  = %s, => %s\n", genES2str(m_compiler->cseLivenessTraits, m_preMergeOut),
                   notDone ? "true" : "false");
        }
#endif // DEBUG
#endif // 0

        return notDone;
    }
};

/*****************************************************************************
 *
 *  Perform a DataFlow forward analysis using the block CSE bitsets:
 *    Inputs:
 *      bbCseGen  - Exact CSEs that are always generated within the block
 *      bbCseIn   - Maximal estimate of CSEs that are/could be available at input to the block
 *      bbCseOut  - Maximal estimate of CSEs that are/could be available at exit to the block
 *
 *    Outputs:
 *      bbCseIn   - Computed CSEs that are available at input to the block
 *      bbCseOut  - Computed CSEs that are available at exit to the block
 */

void Compiler::optValnumCSE_DataFlow()
{

#ifdef DEBUG
    if (verbose)
    {
        printf("\nPerforming DataFlow for ValnumCSE's\n");
    }
#endif // DEBUG

    CSE_DataFlow cse(this);

    // Modified dataflow algorithm for available expressions.
    DataFlow cse_flow(this);

    cse_flow.ForwardAnalysis(cse);

#ifdef DEBUG
    if (verbose)
    {
        printf("\nAfter performing DataFlow for ValnumCSE's\n");

        for (BasicBlock* const block : Blocks())
        {
            printf(FMT_BB "\n in: ", block->bbNum);
            optPrintCSEDataFlowSet(block->bbCseIn);
            printf("\ngen: ");
            optPrintCSEDataFlowSet(block->bbCseGen);
            printf("\nout: ");
            optPrintCSEDataFlowSet(block->bbCseOut);
            printf("\n");
        }

        printf("\n");
    }
#endif // DEBUG
}

//------------------------------------------------------------------------
// optValnumCSE_ImpliedExcSet: Compute exceptions that cannot be raised once a tree has
//   been evaluated without raising an exception.
//
// Arguments:
//    tree - the tree
//
// Return Value:
//    A liberal exception set. Each indirection in the tree proves that its base address is
//    non-null and each integer division proves that it did not divide by zero or overflow.
//    Earlier phases may have marked these operations as unable to fault, which removes the
//    exceptions from their VNs, but other trees with the same operands still carry them.
//
ValueNum Compiler::optValnumCSE_ImpliedExcSet(GenTree* tree)
{
    class ImpliedExcSetVisitor final : public GenTreeVisitor<ImpliedExcSetVisitor>
    {
    public:
        enum
        {
            DoPreOrder = true,
        };

        ValueNum m_excSet;

        ImpliedExcSetVisitor(Compiler* compiler)
            : GenTreeVisitor<ImpliedExcSetVisitor>(compiler)
            , m_excSet(compiler->vnStore->VNForEmptyExcSet())
        {
        }

        fgWalkResult PreOrderVisit(GenTree** use, GenTree* user)
        {
            GenTree* const node = *use;

            GenTree* addr = nullptr;
            if (node->OperIsIndir())
            {
                addr = node->AsIndir()->Addr();
            }
            else if (node->OperIs(GT_ARR_LENGTH, GT_MDARR_LENGTH, GT_MDARR_LOWER_BOUND))
            {
                addr = node->AsArrCommon()->ArrRef();
            }

            ValueNumStore* const vnStore = m_compiler->vnStore;

            if (addr != nullptr)
            {
                m_excSet = vnStore->VNExcSetUnion(m_excSet,
                                                  m_compiler->fgValueNumberIndirNullCheckExceptions(addr).GetLiberal());
            }
            else if (node->OperIs(GT_DIV, GT_UDIV, GT_MOD, GT_UMOD) && varTypeIsIntegral(node))
            {
                m_excSet = vnStore->VNExcSetUnion(m_excSet, m_compiler
                                                                ->fgValueNumberDivisionExceptions(node->OperGet(),
                                                                                                  node->gtGetOp1(),
                                                                                                  node->gtGetOp2())
                                                                .GetLiberal());
            }

            return fgWalkResult::WALK_CONTINUE;
        }
    };

    ImpliedExcSetVisitor visitor(this);
    visitor.WalkTree(&tree, nullptr);
    return visitor.m_excSet;
}

//---------------------------------------------------------------------------
// optValnumCSE_Availability:
//
//     Using the information computed by CSE_DataFlow determine for each
//     CSE whether the CSE is a definition (if the CSE was not available)
//     or if the CSE is a use (if the CSE was previously made available).
//     The implementation iterates over all blocks setting 'available_cses'
//     to the CSEs that are available at input to the block.
//     When a CSE expression is encountered it is classified as either
//     as a definition (if the CSE is not in the 'available_cses' set) or
//     as a use (if the CSE is in the 'available_cses' set).  If the CSE
//     is a definition then it is added to the 'available_cses' set.
//
//     This algorithm uncovers the defs and uses gradually and as it does
//     so it also builds the exception set that all defs make: 'defExcSetCurrent'
//     and the exception set that the uses we have seen depend upon: 'defExcSetPromise'.
//
//     Typically expressions with the same normal ValueNum generate exactly the
//     same exception sets. There are two way that we can get different exception
//     sets with the same Normal value number.
//
//     1. We used an arithmetic identiity:
//        e.g. (p.a + q.b) * 0   :: The normal value for the expression is zero
//                                  and we have NullPtrExc(p) and NullPtrExc(q)
//        e.g. (p.a - p.a)       :: The normal value for the expression is zero
//                                  and we have NullPtrExc(p)
//     2. We stored an expression into a LclVar or into Memory and read it later
//        e.g. t = p.a;
//             e1 = (t + q.b)    :: e1 has one NullPtrExc and e2 has two.
//             e2 = (p.a + q.b)     but both compute the same normal value
//        e.g. m.a = p.a;
//             e1 = (m.a + q.b)  :: e1 and e2 have different exception sets.
//             e2 = (p.a + q.b)     but both compute the same normal value
//     3. An earlier phase proved that an operation cannot fault in one place but not
//        in another, e.g. local assertion prop marks only some indirections of the
//        same address as non-faulting.
//
//     A use may also rely on exceptions that a def rules out by executing even though
//     they are not in the def's exception set (see optValnumCSE_ImpliedExcSet). This
//     handles case 3.
//
void Compiler::optValnumCSE_Availability()
{
#ifdef DEBUG
    if (verbose)
    {
        printf("Labeling the CSEs with Use/Def information\n");
    }
#endif
    EXPSET_TP available_cses = BitVecOps::MakeEmpty(cseLivenessTraits);

    for (BasicBlock* const block : Blocks())
    {
        // Make the block publicly available

        compCurBB = block;

        // Retrieve the available CSE's at the start of this block

        BitVecOps::Assign(cseLivenessTraits, available_cses, block->bbCseIn);

        // Walk the statement trees in this basic block

        for (Statement* const stmt : block->NonPhiStatements())
        {
            // We walk the tree in the forwards direction (bottom up)

            for (GenTree* const tree : stmt->TreeList())
            {
                bool isUse = false;
                bool isDef = false;

                if (IS_CSE_INDEX(tree->gtCSEnum))
                {
                    unsigned CSEnum               = GET_CSE_INDEX(tree->gtCSEnum);
                    unsigned cseAvailBit          = getCSEAvailBit(CSEnum);
                    unsigned cseAvailCrossCallBit = getCSEAvailCrossCallBit(CSEnum);
                    CSEdsc*  desc                 = optCSEfindDsc(CSEnum);
                    weight_t stmw                 = block->getBBWeight(this);

                    isUse = BitVecOps::IsMember(cseLivenessTraits, available_cses, cseAvailBit);
                    isDef = !isUse; // If is isn't a CSE use, it is a CSE def

                    // A use can avoid a reload if the value is still available
                    // when we treat calls as killing all available expressions.
                    const bool crossesCall =
                        isUse && !BitVecOps::IsMember(cseLivenessTraits, available_cses, cseAvailCrossCallBit);
#ifdef DEBUG
                    // A value unavailable on entry to the definition cannot be
                    // available under the stricter call-kill rule either.
                    if (isDef)
                    {
                        assert(!BitVecOps::IsMember(cseLivenessTraits, available_cses, cseAvailCrossCallBit));
                    }

                    if (verbose)
                    {
                        printf(FMT_BB " ", block->bbNum);
                        printTreeID(tree);

                        printf(" %s of " FMT_CSE " [weight=%s]%s\n", isUse ? "Use" : "Def", CSEnum, refCntWtd2str(stmw),
                               crossesCall ? " *** Live Across Call ***" : "");
                    }
#endif // DEBUG

                    // Have we decided to abandon work on this CSE?
                    if (desc->defExcSetPromise == ValueNumStore::NoVN)
                    {
                        // This candidate had defs with differing liberal exc set VNs
                        // We have abandoned CSE promotion for this candidate

                        // Clear the CSE flag
                        tree->gtCSEnum = NO_CSE;

                        JITDUMP(" Abandoned - CSE candidate has defs with different exception sets!\n");
                        continue;
                    }

                    // Record the exception set for tree's liberal value number
                    //
                    ValueNum theLiberalExcSet = vnStore->VNExceptionSet(tree->gtVNPair.GetLiberal());

                    // Is this a CSE use or a def?

                    if (isDef)
                    {
                        // This is a CSE def

                        // Besides the exceptions in its own VN, a def rules out the exceptions that the
                        // operations it evaluates would raise if they could fault.
                        //
                        ValueNum defExcSet = theLiberalExcSet;
                        if (desc->csdMixedExcSets)
                        {
                            defExcSet = vnStore->VNExcSetUnion(theLiberalExcSet, optValnumCSE_ImpliedExcSet(tree));
                        }

                        // Is defExcSetCurrent still set to the uninit marker value of VNForNull() ?
                        if (desc->defExcSetCurrent == vnStore->VNForNull())
                        {
                            // This is the first time visited, so record this defs exception set
                            desc->defExcSetCurrent = defExcSet;
                        }
                        else if (desc->defExcSetCurrent != defExcSet)
                        {
                            // We will change the value of desc->defExcSetCurrent to be the intersection of
                            // these two sets.
                            // This is the set of exceptions that all CSE defs have (that we have visited so
                            // far)
                            //
                            ValueNum intersectionExcSet =
                                vnStore->VNExcSetIntersection(desc->defExcSetCurrent, defExcSet);
#ifdef DEBUG
                            if (this->verbose)
                            {
                                printf(">>> defExcSetCurrent is ");
                                vnStore->vnDumpExc(this, desc->defExcSetCurrent);
                                printf("\n");

                                printf(">>> defExcSet is ");
                                vnStore->vnDumpExc(this, defExcSet);
                                printf("\n");

                                printf(">>> the intersectionExcSet is ");
                                vnStore->vnDumpExc(this, intersectionExcSet);
                                printf("\n");
                            }
#endif // DEBUG

                            // Change the defExcSetCurrent to be a subset of its prior value
                            //
                            assert(vnStore->VNExcIsSubset(desc->defExcSetCurrent, intersectionExcSet));
                            desc->defExcSetCurrent = intersectionExcSet;
                        }

                        // Have we seen a CSE use and made a promise of an exception set?
                        //
                        if (desc->defExcSetPromise != vnStore->VNForEmptyExcSet())
                        {
                            // The exception set held in desc->defExcSetPromise must be a subset of defExcSet
                            //
                            if (vnStore->VNExcIsSubset(defExcSet, desc->defExcSetPromise))
                            {
                                // This new def still satisfies any promise made to all the CSE uses that we have
                                // encountered
                                //
                            }
                            else // This CSE def doesn't satisfy one of the exceptions already promised to a CSE use
                            {
                                // So, we will abandon all CSE promotions for this candidate
                                //
                                // We use the marker value of NoVN to indicate that we
                                // should abandon this CSE candidate
                                //
                                desc->defExcSetPromise = ValueNumStore::NoVN;
                                tree->gtCSEnum         = NO_CSE;

                                JITDUMP(" Abandon - CSE candidate has defs with exception sets that do not satisfy "
                                        "some CSE use\n");
                                continue;
                            }
                        }

                        // If we get here we have accepted this node as a valid CSE def

                        desc->csdDefCount += 1;
                        desc->csdDefWtCnt += stmw;

                        // Mark the node as a CSE definition

                        tree->gtCSEnum = TO_CSE_DEF(tree->gtCSEnum);

                        // This CSE becomes available after this def
                        BitVecOps::AddElemD(cseLivenessTraits, available_cses, cseAvailBit);
                        BitVecOps::AddElemD(cseLivenessTraits, available_cses, cseAvailCrossCallBit);
                    }
                    else // We are visiting a CSE use
                    {
                        assert(isUse);

                        // If the CSE use has no requirements for an exception set then we don't have to do anything
                        // here
                        //
                        if (theLiberalExcSet != vnStore->VNForEmptyExcSet())
                        {
                            // Are we visiting a use first, before visiting any defs of this CSE?
                            // This is an atypical case that can occur with a bottom tested loop.
                            //
                            // Is defExcSetCurrent still set to the uninit marker value of VNForNull() ?
                            if (desc->defExcSetCurrent == vnStore->VNForNull())
                            {
                                // Update defExcSetPromise, this is our required exception set for all CSE defs
                                // that we encounter later.
                                //
                                // We could see multiple uses before a def, so we require the Union of all exception
                                // sets
                                //
                                desc->defExcSetPromise =
                                    vnStore->VNExcSetUnion(desc->defExcSetPromise, theLiberalExcSet);
                            }
                            else // we have already seen a def for this CSE and defExcSetCurrent is setup
                            {
                                if (vnStore->VNExcIsSubset(desc->defExcSetCurrent, theLiberalExcSet))
                                {
                                    // The current set of exceptions produced by all CSE defs have (that we have
                                    // visited so far) meets our requirement
                                    //
                                    // Add any exception items to the defExcSetPromise set
                                    //
                                    desc->defExcSetPromise =
                                        vnStore->VNExcSetUnion(desc->defExcSetPromise, theLiberalExcSet);
                                }
                            }

                            // At this point defExcSetPromise contains all of the exception items that we can promise
                            // here.
                            //
                            if (!vnStore->VNExcIsSubset(desc->defExcSetPromise, theLiberalExcSet))
                            {
                                // We can't safely make this into a CSE use, because this
                                // CSE use has an exception set item that is not promised
                                // by all of our CSE defs.
                                //
                                // We will omit this CSE use from the graph and proceed,
                                // the other uses and defs can still participate in the CSE optimization.

                                // So this can't be a CSE use
                                tree->gtCSEnum = NO_CSE;

                                JITDUMP(" NO_CSE - This use has an exception set item that isn't contained in the "
                                        "defs!\n");
                                continue;
                            }
                        }

                        // When we get here we have accepted this node as a valid CSE use

                        if (crossesCall)
                        {
                            desc->csdLiveAcrossCall = true;
                            desc->csdCallUseWtCnt += stmw;
                        }

                        desc->csdUseCount += 1;
                        desc->csdUseWtCnt += stmw;
                    }
                }

                // In order to determine if a CSE is live across a call, we model availability using two bits and
                // kill all of the cseAvailCrossCallBit for each CSE whenever we see a GT_CALL (unless the call
                // generates a CSE).
                //
                if (tree->OperIs(GT_CALL))
                {
                    // Check for the common case of an already empty available_cses set
                    // and thus nothing needs to be killed
                    //
                    if (!(BitVecOps::IsEmpty(cseLivenessTraits, available_cses)))
                    {
                        if (isUse)
                        {
                            // For a CSE Use we will assume that the CSE logic will replace it with a CSE LclVar and
                            // not make the call so kill nothing
                        }
                        else
                        {
                            // partially kill any cse's that are currently alive (using the cseCallKillsMask set)
                            //
                            BitVecOps::IntersectionD(cseLivenessTraits, available_cses, cseCallKillsMask);

                            // In async state machines, make all byref CSEs unavailable after suspension points.
                            if (tree->AsCall()->IsAsync() && compIsAsync())
                            {
                                BitVecOps::IntersectionD(cseLivenessTraits, available_cses, cseAsyncKillsMask);
                            }

                            if (isDef)
                            {
                                // We can have a GT_CALL that produces a CSE,
                                // (i.e. HELPER.CORINFO_HELP_GETSHARED_*STATIC_BASE or
                                // CORINFO_HELP_TYPEHANDLE_TO_RUNTIMETYPE)
                                //
                                // The CSE becomes available after the call, so set the cseAvailCrossCallBit bit in
                                // available_cses
                                //
                                unsigned CSEnum               = GET_CSE_INDEX(tree->gtCSEnum);
                                unsigned cseAvailCrossCallBit = getCSEAvailCrossCallBit(CSEnum);

                                BitVecOps::AddElemD(cseLivenessTraits, available_cses, cseAvailCrossCallBit);
                            }
                        }
                    }
                }
            }
        }
    }
}

//------------------------------------------------------------------------
// CSE_HeuristicCommon: construct basic CSE heuristic
//
// Arguments;
//  pCompiler - compiler instance
//
// Notes:
//  This creates the basic CSE heuristic. It never does any CSEs.
//
CSE_HeuristicCommon::CSE_HeuristicCommon(Compiler* pCompiler)
    : m_compiler(pCompiler)
{
    m_addCSEcount  = 0; /* Count of the number of LclVars for CSEs that we added */
    sortTab        = nullptr;
    sortSiz        = 0;
    madeChanges    = false;
    enableConstCSE = Compiler::optConstantCSEEnabled();
#if defined(TARGET_AMD64)
    cntCalleeTrashInt = pCompiler->get_CNT_CALLEE_TRASH_INT();
    cntCalleeTrashFlt = pCompiler->get_CNT_CALLEE_TRASH_FLOAT();
    cntCalleeTrashMsk = pCompiler->get_CNT_CALLEE_TRASH_MASK();
#endif // TARGET_AMD64

#ifdef DEBUG
    // Track the order of CSEs done (candidate number)
    //
    CompAllocator allocator = m_compiler->getAllocator(CMK_CSE);
    m_sequence              = new (allocator) jitstd::vector<unsigned>(allocator);
#endif

    JITDUMP("CONST CSE is %s\n", enableConstCSE ? "enabled" : "disabled");
}

//------------------------------------------------------------------------
// CanConsiderTree: check if this tree can be a CSE candidate
//
// Arguments:
//   tree - tree in question
//   isReturn - true if tree is part of a return statement
//
// Returns:
//    true if this tree can be a CSE candidate
//
// Notes:
//   This currently does both legality and profitability checks.
//   Eventually it should just do legality checks.
//
bool CSE_HeuristicCommon::CanConsiderTree(GenTree* tree, bool isReturn)
{
    // Don't allow CSE of constants if it is disabled
    //
    if (tree->IsIntegralConst())
    {
        if (!enableConstCSE &&
            // Unconditionally allow these constant handles to be CSE'd
            !tree->IsIconHandle(GTF_ICON_STATIC_HDL) && !tree->IsIconHandle(GTF_ICON_CLASS_HDL) &&
            !tree->IsIconHandle(GTF_ICON_STR_HDL) && !tree->IsIconHandle(GTF_ICON_OBJ_HDL))
        {
            return false;
        }
    }

    if (varTypeIsStruct(tree->gtType) && !varTypeIsSIMD(tree->gtType))
    {
        // Don't allow non-SIMD struct CSEs under a return; we don't fully
        // re-morph these if we introduce a CSE store, and so may create
        // IR that lower is not yet prepared to handle.
        //
        if (isReturn)
        {
            return false;
        }

        // Skip all multireg nodes. The locals we introduce cannot be
        // enregistered in multiple registers since we do not promote them, so
        // they would always be spilled. Also, for correctness we would need to
        // DNER existing store destinations when replacing the CSE uses and we
        // do not currently do that.
        //
        if (tree->IsMultiRegNode())
        {
            return false;
        }
    }

    // No good if the expression contains side effects or if it was marked as DONT CSE
    //
    if (tree->gtFlags & (GTF_ASG | GTF_DONT_CSE))
    {
        return false;
    }

    var_types type = tree->TypeGet();

    if (type == TYP_VOID)
    {
        return false;
    }

    // Ignore occurrences that would save too little work.
    if (tree->GetCostEx() < Compiler::MIN_CSE_COST)
    {
        return false;
    }

    genTreeOps oper = tree->OperGet();

#if !CSE_CONSTS
    //  Don't bother with constants
    //
    if (tree->OperIsConst())
    {
        return false;
    }
#endif

    // Check for special cases
    //
    switch (oper)
    {
        case GT_CALL:
        {
            GenTreeCall* const call = tree->AsCall();

            // Don't mark calls to allocation helpers as CSE candidates.
            // Marking them as CSE candidates usually blocks CSEs rather than enables them.
            // A typical case is:
            // [1] GT_IND(x) = GT_CALL ALLOC_HELPER
            // ...
            // [2] y = GT_IND(x)
            // ...
            // [3] z = GT_IND(x)
            // If we mark CALL ALLOC_HELPER as a CSE candidate, we later discover
            // that it can't be a CSE def because GT_INDs in [2] and [3] can cause
            // more exceptions (NullRef) so we abandon this CSE.
            // If we don't mark CALL ALLOC_HELPER as a CSE candidate, we are able
            // to use GT_IND(x) in [2] as a CSE def.
            if (call->IsHelperCall() && Compiler::s_helperCallProperties.IsAllocator(call->GetHelperNum()))
            {
                return false;
            }

            // If we have a simple helper call with no other persistent side-effects
            // then we allow this tree to be a CSE candidate
            //
            if (m_compiler->gtTreeHasSideEffects(tree, GTF_PERSISTENT_SIDE_EFFECTS, /* ignoreCctors */ true))
            {
                return false;
            }
        }
        break;

        case GT_IND:
            // TODO-CQ: Review this...
            /* We try to cse GT_ARR_ELEM nodes instead of GT_IND(GT_ARR_ELEM).
                Doing the first allows cse to also kick in for code like
                "GT_IND(GT_ARR_ELEM) = GT_IND(GT_ARR_ELEM) + xyz", whereas doing
                the second would not allow it */

            if (tree->AsOp()->gtOp1->OperIs(GT_ARR_ELEM))
            {
                return false;
            }
            break;

        case GT_CNS_LNG:
#ifndef TARGET_64BIT
            return false; // Don't CSE 64-bit constants on 32-bit platforms
#endif
        case GT_CNS_INT:
        case GT_CNS_DBL:
        case GT_CNS_STR:
#if defined(FEATURE_SIMD)
        case GT_CNS_VEC:
#endif // FEATURE_SIMD
#if defined(FEATURE_MASKED_HW_INTRINSICS)
        case GT_CNS_MSK:
#endif // FEATURE_MASKED_HW_INTRINSICS
            break;

        case GT_ARR_ELEM:
        case GT_ARR_LENGTH:
        case GT_MDARR_LENGTH:
        case GT_MDARR_LOWER_BOUND:
            break;

        case GT_LCL_VAR:
            return false; // Can't CSE a volatile LCL_VAR

        case GT_NEG:
        case GT_NOT:
        case GT_BSWAP:
        case GT_BSWAP16:
        case GT_BITCAST:
            break;

        case GT_SUB:
        case GT_DIV:
        case GT_MOD:
        case GT_UDIV:
        case GT_UMOD:
        case GT_OR:
        case GT_AND:
        case GT_XOR:
        case GT_RSH:
        case GT_RSZ:
        case GT_ROL:
        case GT_ROR:
            break;

        case GT_ADD: // Check for ADDRMODE flag on these operators
        case GT_MUL:
        case GT_LSH:
        case GT_CAST:
            if (tree->IsPartOfAddressMode())
            {
                return false;
            }
            break;

        case GT_EQ:
        case GT_NE:
        case GT_LT:
        case GT_LE:
        case GT_GE:
        case GT_GT:
            break;

#ifdef FEATURE_HW_INTRINSICS
        case GT_HWINTRINSIC:
        {
            GenTreeHWIntrinsic* hwIntrinsicNode = tree->AsHWIntrinsic();
            assert(hwIntrinsicNode != nullptr);
            HWIntrinsicCategory category = HWIntrinsicInfo::lookupCategory(hwIntrinsicNode->GetHWIntrinsicId());

            switch (category)
            {
#ifdef TARGET_XARCH
                case HW_Category_SimpleSIMD:
                case HW_Category_IMM:
                case HW_Category_Scalar:
                case HW_Category_SIMDScalar:
                case HW_Category_Helper:
                    break;
#elif defined(TARGET_ARM64)
                case HW_Category_SIMD:
                case HW_Category_SIMDByIndexedElement:
                case HW_Category_ShiftLeftByImmediate:
                case HW_Category_ShiftRightByImmediate:
                case HW_Category_Scalar:
                case HW_Category_Helper:
                    break;
#endif

                case HW_Category_MemoryLoad:
                case HW_Category_MemoryStore:
                case HW_Category_Special:
                default:
                    return false;
            }

            if (hwIntrinsicNode->OperIsMemoryStore())
            {
                // NI_BMI2_MultiplyNoFlags, etc...
                return false;
            }
            if (hwIntrinsicNode->OperIsMemoryLoad())
            {
                // NI_AVX2_BroadcastScalarToVector128, NI_AVX2_GatherVector128, etc...
                return false;
            }
        }
        break;

#endif // FEATURE_HW_INTRINSICS

        case GT_INTRINSIC:
            break;

        case GT_BLK:
        case GT_LCL_FLD:
            // TODO-1stClassStructs: support CSE for enregisterable TYP_STRUCTs.
            if (!varTypeIsEnregisterable(type))
            {
                return false;
            }
            break;

        case GT_COMMA:
            if (tree->gtEffectiveVal()->OperIs(GT_FIELD_LIST))
            {
                return false;
            }
            break;

        case GT_COLON:
        case GT_QMARK:
        case GT_NOP:
        case GT_GCPOLL:
        case GT_RETURN:
            return false; // Currently the only special nodes that we hit
                          // that we know that we don't want to CSE

        default:
            return false;
    }

    ValueNumStore* const vnStore = m_compiler->GetValueNumStore();

    ValueNum valueVN = vnStore->VNNormalValue(tree->GetVN(VNK_Liberal));
    if (ValueNumStore::isReservedVN(valueVN) && (valueVN != ValueNumStore::VNForNull()))
    {
        return false;
    }

    // We want to CSE simple constant leaf nodes, but we don't want to
    // CSE non-leaf trees that compute CSE constant values.
    // Instead we let the Value Number based Assertion Prop phase handle them.
    //
    // Here, unlike the rest of optCSE, we use the conservative value number
    // rather than the liberal one, since the conservative one
    // is what the Value Number based Assertion Prop will use
    // and the point is to avoid optimizing cases that it will
    // handle.
    //
    if (!tree->OperIsLeaf() && vnStore->IsVNConstant(vnStore->VNConservativeNormalValue(tree->gtVNPair)))
    {
        return false;
    }

    return true;
}

#ifdef DEBUG

//------------------------------------------------------------------------
// DumpMetrics: dump post-CSE metrics
//
void CSE_HeuristicCommon::DumpMetrics()
{
    printf(" %s", Name());
    printf(" seq ");
    for (unsigned i = 0; i < m_sequence->size(); i++)
    {
        printf("%s%i", (i == 0) ? "" : ",", (*m_sequence)[i]);
    }
}

//------------------------------------------------------------------------
// CSE_HeuristicRandom: construct random CSE heuristic
//
// Arguments;
//  pCompiler - compiler instance
//
// Notes:
//  This creates the random CSE heuristic. It does CSEs randomly, with some
//  predetermined likelihood (set by config or by stress).
//
CSE_HeuristicRandom::CSE_HeuristicRandom(Compiler* pCompiler)
    : CSE_HeuristicCommon(pCompiler)
{
    m_cseRNG.Init(m_compiler->info.compMethodHash() ^ JitConfig.JitRandomCSE());
}

//------------------------------------------------------------------------
// Announce: describe heuristic in jit dump
//
void CSE_HeuristicRandom::Announce()
{
    JITDUMP("JitRandomCSE is enabled with salt %d\n", JitConfig.JitRandomCSE());
}

//------------------------------------------------------------------------
// ConsiderTree: check if this tree can be a CSE candidate
//
// Arguments:
//   tree - tree in question
//   isReturn - true if tree is part of a return statement
//
// Returns:
//    true if this tree can be a CSE candidate
//
bool CSE_HeuristicRandom::ConsiderTree(GenTree* tree, bool isReturn)
{
    return CanConsiderTree(tree, isReturn);
}

//------------------------------------------------------------------------
// ConsiderCandidates: examine candidates and perform CSEs.
//
void CSE_HeuristicRandom::ConsiderCandidates()
{
    // Generate a random permutation of all candidates.
    // We rely on the fact that SortCandidates set up
    // sortTab to be a copy of m_compiler->optCSEtab.
    //
    const unsigned n = m_compiler->optCSECandidateCount;

    if (n == 0)
    {
        // No candidates
        return;
    }

    // Fill sortTab with random permutation of the optCSETab
    // (via the "inside-out" Fisher-Yates shuffle)
    //
    sortTab = new (m_compiler, CMK_CSE) CSEdsc*[n];

    for (unsigned i = 0; i < n; i++)
    {
        // Choose j in [0...i]
        //
        const unsigned j = m_cseRNG.Next(i + 1);
        if (i != j)
        {
            sortTab[i] = sortTab[j];
        }
        sortTab[j] = m_compiler->optCSEtab[i];
    }

    // Randomly perform the first K of these CSEs
    // where K is uniform within [1...n].
    //
    unsigned k = m_cseRNG.Next(n) + 1;

    CSEdsc** ptr = sortTab;
    for (; (k > 0); k--, ptr++)
    {
        const int     attempt = m_compiler->optCSEattempt++;
        CSEdsc* const dsc     = *ptr;
        CSE_Candidate candidate(dsc);

        JITDUMP("\nRandomly attempting " FMT_CSE "\n", candidate.CseIndex());
        JITDUMP("CSE Expression : \n");
        JITDUMPEXEC(m_compiler->gtDispTree(candidate.Expr()));
        JITDUMP("\n");

#ifdef DEBUG
        if (m_compiler->optConfigDisableCSE2())
        {
            continue;
        }
#endif

        if (dsc->defExcSetPromise == ValueNumStore::NoVN)
        {
            JITDUMP("Abandoned " FMT_CSE " because we had defs with different Exc sets\n", candidate.CseIndex());
            continue;
        }

        candidate.InitializeCounts();

        if (candidate.UseCount() == 0)
        {
            JITDUMP("Skipped " FMT_CSE " because use count is 0\n", candidate.CseIndex());
            continue;
        }

        if ((dsc->csdDefCount <= 0) || (dsc->csdUseCount == 0))
        {
            // If we reach this point, then the CSE def was incorrectly marked or the
            // block with this use is unreachable. So skip and go to the next CSE.
            // Without the "continue", we'd generate bad code in retail.
            // Commented out a noway_assert(false) here due to bug: 3290124.
            // The problem is if there is sub-graph that is not reachable from the
            // entry point, the CSE flags propagated, would be incorrect for it.
            continue;
        }

        PerformCSE(&candidate);
        madeChanges = true;
    }
}

//------------------------------------------------------------------------
// CSE_HeuristicReplay: construct replay CSE heuristic
//
// Arguments;
//  pCompiler - compiler instance
//
// Notes:
//  This creates the replay CSE heuristic. It does CSEs specifed by
//  the ArrayConfig parsing of JitReplayCSE.
//
CSE_HeuristicReplay::CSE_HeuristicReplay(Compiler* pCompiler)
    : CSE_HeuristicCommon(pCompiler)
{
}

//------------------------------------------------------------------------
// Announce: describe heuristic in jit dump
//
void CSE_HeuristicReplay::Announce()
{
    JITDUMP("JitReplayCSE is enabled with config %s\n", JitConfig.JitReplayCSE());
}

//------------------------------------------------------------------------
// ConsiderTree: check if this tree can be a CSE candidate
//
// Arguments:
//   tree - tree in question
//   isReturn - true if tree is part of a return statement
//
// Returns:
//    true if this tree can be a CSE candidate
//
bool CSE_HeuristicReplay::ConsiderTree(GenTree* tree, bool isReturn)
{
    return CanConsiderTree(tree, isReturn);
}

//------------------------------------------------------------------------
// ConsiderCandidates: examine candidates and perform CSEs.
//
// Notes:
//   Simply follows the script provided.
//
void CSE_HeuristicReplay::ConsiderCandidates()
{
    const unsigned n = m_compiler->optCSECandidateCount;

    if (n == 0)
    {
        // No candidates
        return;
    }

    ConfigIntArray JitReplayCSEArray;
    JitReplayCSEArray.EnsureInit(JitConfig.JitReplayCSE());

    for (unsigned i = 0; i < JitReplayCSEArray.GetLength(); i++)
    {
        // optCSEtab is 0-based; candidate numbers are 1-based
        //
        const int index = JitReplayCSEArray.GetData()[i] - 1;

        if ((index < 0) || (index >= (int)n))
        {
            JITDUMP("Invalid candidate number %d\n", index + 1);
            continue;
        }
        const int     attempt = m_compiler->optCSEattempt++;
        CSEdsc* const dsc     = m_compiler->optCSEtab[index];
        CSE_Candidate candidate(dsc);

        JITDUMP("\nReplay attempting " FMT_CSE "\n", candidate.CseIndex());
        JITDUMP("CSE Expression : \n");
        JITDUMPEXEC(m_compiler->gtDispTree(candidate.Expr()));
        JITDUMP("\n");

        if (!dsc->IsViable())
        {
            JITDUMP("Abandoned " FMT_CSE " -- not viable\n", candidate.CseIndex());
            continue;
        }

        PerformCSE(&candidate);
        madeChanges = true;
    }
}

#endif // DEBUG

// From PolicyGradient
// Greedy/Base: 35483 methods, 8669 better, 23752 same, 3061 worse,  1.0041 geomean

double CSE_HeuristicParameterized::s_defaultParameters[CSE_HeuristicParameterized::numParameters] =
    {0.2425,  0.2479, 0.1089,  -0.2363, 0.2472, -0.0559, -0.8418, -0.0585, -0.2773, 0.0000,  0.0213,  -0.4116, 0.0000,
     -0.0922, 0.2593, -0.0315, -0.0745, 0.2607, 0.3475,  -0.0590, -0.3177, -0.6883, -0.4998, -0.3220, -0.2268};

//------------------------------------------------------------------------
// CSE_HeuristicParameterized: CSE heuristic using parameterized, linear profitability model
//
// Arguments;
//  pCompiler - compiler instance
//
CSE_HeuristicParameterized::CSE_HeuristicParameterized(Compiler* pCompiler)
    : CSE_HeuristicCommon(pCompiler)
{
    // Default parameter values...
    //
    for (unsigned i = 0; i < numParameters; i++)
    {
        m_parameters[i] = s_defaultParameters[i];
    }

    // These get set during...
    //
    m_localWeights = nullptr;

    // Stopping "parameter"
    //
    m_registerPressure = CNT_CALLEE_TRASH_FOR_CSE + CNT_CALLEE_SAVED_FOR_CSE;

    // Verbose
    //
    m_verbose = (JitConfig.JitRLCSEVerbose() > 0);

#ifdef DEBUG
    m_verbose |= m_compiler->verbose;
    CompAllocator allocator = m_compiler->getAllocator(CMK_CSE);
    m_likelihoods           = new (allocator) jitstd::vector<double>(allocator);
#endif
}

//------------------------------------------------------------------------
// ConsiderCandidates: examine candidates and perform CSEs.
//
void CSE_HeuristicParameterized::ConsiderCandidates()
{
    const int numCandidates = m_compiler->optCSECandidateCount;
    sortTab                 = new (m_compiler, CMK_CSE) CSEdsc*[numCandidates];
    sortSiz                 = numCandidates * sizeof(*sortTab);
    memcpy(sortTab, m_compiler->optCSEtab, sortSiz);

    // Capture distribution of enregisterable local var weights.
    //
    CaptureLocalWeights();
    GreedyPolicy();
}

//------------------------------------------------------------------------
// ConsiderTree: check if this tree can be a CSE candidate
//
// Arguments:
//   tree - tree in question
//   isReturn - true if tree is part of a return statement
//
// Returns:
//    true if this tree can be a CSE candidate
//
bool CSE_HeuristicParameterized::ConsiderTree(GenTree* tree, bool isReturn)
{
    return CanConsiderTree(tree, isReturn);
}

//------------------------------------------------------------------------
// CaptureLocalWeights: build a sorted vector of normalized enregisterable
//   local weights (highest to lowest)
//
// Notes:
//    Used to estimate where the temp introduced by a CSE would rank compared
//    to other locals in the method, as they compete for registers.
//
void CSE_HeuristicParameterized::CaptureLocalWeights()
{
    JITDUMP("Local weight table...\n");
    CompAllocator allocator = m_compiler->getAllocator(CMK_SSA);
    m_localWeights          = new (allocator) jitstd::vector<double>(allocator);

    for (unsigned trackedIndex = 0; trackedIndex < m_compiler->lvaTrackedCount; trackedIndex++)
    {
        LclVarDsc* const varDsc = m_compiler->lvaGetDescByTrackedIndex(trackedIndex);

        // Locals with no references aren't enregistered
        //
        if (varDsc->lvRefCnt() == 0)
        {
            continue;
        }

        // Some LclVars always have stack homes
        //
        if (varDsc->lvDoNotEnregister)
        {
            continue;
        }

        // Only consider for integral types
        //
        if (varTypeIsFloating(varDsc->TypeGet()) || varTypeIsMask(varDsc->TypeGet()))
        {
            continue;
        }

        JITDUMP("V%02u," FMT_WT "\n", m_compiler->lvaGetLclNum(varDsc), varDsc->lvRefCntWtd());
        m_localWeights->push_back(varDsc->lvRefCntWtd() / BB_UNITY_WEIGHT);
    }
}

//------------------------------------------------------------------------
// GreedyPolicy: use a greedy policy
//
// Notes:
//   This always performs the most-preferred choice, using lower candidate number
//   as a tie-breaker.
//
void CSE_HeuristicParameterized::GreedyPolicy()
{
    RLDUMP("RL using greedy policy\n");

    // Number of choices is num candidates + 1, since
    // early stopping is also a choice.
    //
    const int          numCandidates = m_compiler->optCSECandidateCount;
    ArrayStack<Choice> choices(m_compiler->getAllocator(CMK_CSE), numCandidates + 1);
    unsigned           numUnmarked       = m_compiler->optCSEunmarks;
    bool               recomputeFeatures = true;

    while (true)
    {
        Choice&       choice = ChooseGreedy(choices, recomputeFeatures);
        CSEdsc* const dsc    = choice.m_dsc;

#ifdef DEBUG
        m_likelihoods->push_back(choice.m_softmax);
#endif

        if (dsc == nullptr)
        {
            break;
        }

        // purge this CSE from sortTab so we won't choose it again
        //
        assert(sortTab[dsc->csdIndex - 1] == dsc);
        sortTab[dsc->csdIndex - 1] = nullptr;

        // ChooseCSE should only choose viable options
        //
        assert(dsc->IsViable());

        CSE_Candidate candidate(dsc);

        if (m_verbose)
        {
            printf("\nRL attempting " FMT_CSE "\n", candidate.CseIndex());
        }

        JITDUMP("CSE Expression : \n");
        JITDUMPEXEC(m_compiler->gtDispTree(candidate.Expr()));
        JITDUMP("\n");

        PerformCSE(&candidate);
        madeChanges        = true;
        choice.m_performed = true;

        // If performing this CSE impacted other CSEs, we need to
        // recompute all cse features.
        //
        unsigned newNumUnmarked = m_compiler->optCSEunmarks;
        assert(newNumUnmarked >= numUnmarked);
        recomputeFeatures = (numUnmarked != newNumUnmarked);
        numUnmarked       = newNumUnmarked;
    }

    return;
}

//------------------------------------------------------------------------
// GetFeatures: extract features for this CSE
//
// Arguments:
//    cse - cse descriptor
//    features - array to fill in with feature values
//
// Notes:
//    Current set of features:
//
//    0. cse costEx
//    1. cse use count weighted (log)
//    2. cse def count weighted (log)
//    3. cse costSz
//    4. cse use count
//    5. cse def count
//    6. cse live across call (0/1)
//    7. cse is int (0/1)
//    8. cse is a constant, but not shared (0/1)
//    9. cse is a shared const (0/1)
//   10. cse cost is MIN_CSE_COST (0/1)
//   11. cse is a constant and live across call (0/1)
//   12. cse is a constant and min cost (0/1)
//   13. cse cost is MIN_CSE_COST (0/1) and cse is live across call (0/1)
//   14. cse is marked GTF_MAKE_CSE (0/1)
//   15. cse num distinct locals
//   16. cse num local occurrences
//   17. cse has call (0/1)
//   18. log (cse use count weighted * costEx)
//   19. log (cse use count weighted * num local occurrences)
//   20. cse "distance" (max postorder num - min postorder num) / num BBs
//   21. cse is "containable" (0/1)
//   22. cse is cheap & containable (0/1)
//   23. is live across call in possible LSRA ordering (0/1)
//
//   -----
//
//   24. log (pressure estimate weight)
//
void CSE_HeuristicParameterized::GetFeatures(CSEdsc* cse, double* features)
{
    for (int i = 0; i < numParameters; i++)
    {
        features[i] = 0;
    }

    if (cse == nullptr)
    {
        GetStoppingFeatures(features);
        return;
    }

    const unsigned char costEx       = cse->csdTreeList.tslTree->GetCostEx();
    const double        deMinimis    = 1e-3;
    const double        deMinimusAdj = -log(deMinimis);

    features[0] = costEx;
    features[1] = deMinimusAdj + log(max(deMinimis, cse->csdUseWtCnt));
    features[2] = deMinimusAdj + log(max(deMinimis, cse->csdDefWtCnt));
    features[3] = cse->csdTreeList.tslTree->GetCostSz();
    features[4] = cse->csdUseCount;
    features[5] = cse->csdDefCount;

    // Boolean features get scaled up so their dynamic range
    // is similar to the features above, roughly [0...5]
    //
    const bool isLiveAcrossCall = cse->csdLiveAcrossCall;

    features[6] = booleanScale * isLiveAcrossCall;
    features[7] = booleanScale * varTypeUsesIntReg(cse->csdTreeList.tslTree->TypeGet());

    const bool isConstant       = cse->csdTreeList.tslTree->OperIsConst();
    const bool isSharedConstant = cse->csdIsSharedConst;

    features[8] = booleanScale * (isConstant & !isSharedConstant);
    features[9] = booleanScale * isSharedConstant;

    const bool isMinCost = (costEx == Compiler::MIN_CSE_COST);
    const bool isLowCost = (costEx <= Compiler::MIN_CSE_COST + 1);

    features[10] = booleanScale * isMinCost;

    // Joint features: constant / low cost CSEs seem to require extra scrutiny
    //
    features[11] = booleanScale * (isConstant & isLiveAcrossCall);
    features[12] = booleanScale * (isConstant & isMinCost);
    features[13] = booleanScale * (isMinCost & isLiveAcrossCall);

    // Is any CSE tree for this candidate marked GTF_MAKE_CSE (hoisting)
    // Also gather data for "distance" metric.
    //
    const unsigned numBBs            = m_compiler->fgBBcount;
    bool           isMakeCse         = false;
    unsigned       minPostorderNum   = numBBs;
    unsigned       maxPostorderNum   = 0;
    BasicBlock*    minPostorderBlock = nullptr;
    BasicBlock*    maxPostorderBlock = nullptr;
    for (treeStmtLst* treeList = &cse->csdTreeList; treeList != nullptr; treeList = treeList->tslNext)
    {
        BasicBlock* const treeBlock    = treeList->tslBlock;
        unsigned          postorderNum = treeBlock->bbPostorderNum;
        if (postorderNum < minPostorderNum)
        {
            minPostorderNum   = postorderNum;
            minPostorderBlock = treeBlock;
        }

        if (postorderNum > maxPostorderNum)
        {
            maxPostorderNum   = postorderNum;
            maxPostorderBlock = treeBlock;
        }

        isMakeCse |= ((treeList->tslTree->gtFlags & GTF_MAKE_CSE) != 0);
    }
    const unsigned blockSpread = maxPostorderNum - minPostorderNum;

    features[14] = booleanScale * isMakeCse;

    // Locals data
    //
    features[15] = cse->numDistinctLocals;
    features[16] = cse->numLocalOccurrences;

    // More
    //
    features[17] = booleanScale * ((cse->csdTreeList.tslTree->gtFlags & GTF_CALL) != 0);
    features[18] = deMinimusAdj + log(max(deMinimis, cse->csdUseCount * cse->csdUseWtCnt));
    features[19] = deMinimusAdj + log(max(deMinimis, cse->numLocalOccurrences * cse->csdUseWtCnt));
    features[20] = booleanScale * ((double)(blockSpread) / numBBs);

    const bool isContainable = cse->csdTreeList.tslTree->OperIs(GT_ADD, GT_NOT, GT_MUL, GT_LSH);
    features[21]             = booleanScale * isContainable;
    features[22]             = booleanScale * (isContainable && isLowCost);

    // LSRA "is live across call"
    //
    bool isLiveAcrossCallLSRA = isLiveAcrossCall;
    if (!isLiveAcrossCallLSRA)
    {
        unsigned count = 0;
        for (BasicBlock* block                                                            = minPostorderBlock;
             block != nullptr && block != maxPostorderBlock && count < blockSpread; block = block->Next(), count++)
        {
            if (block->HasFlag(BBF_HAS_CALL))
            {
                isLiveAcrossCallLSRA = true;
                break;
            }
        }
    }
    features[23] = booleanScale * isLiveAcrossCallLSRA;
}

//------------------------------------------------------------------------
// GetStoppingFeatures: extract features for stopping CSE
//
// Arguments:
//    features - array to fill in with feature values
//
// Notes:
//
// Stopping features
//
//   24. int register pressure weight estimate (log)
//
// All boolean features are scaled up by booleanScale so their
// numeric range is similar to the non-boolean features
//
void CSE_HeuristicParameterized::GetStoppingFeatures(double* features)
{
    // Estimate the (log) weight at which a new CSE would cause a spill
    // if m_registerPressure registers were initially available.
    //
    // Todo (perhaps) also adjust weight distribution as we perform CSEs
    //
    //  "remove" weight per local use occurrences * weightUses
    //  "add" weight of the CSE temp times * (weigh defs*2) + weightUses
    //
    const double deMinimis     = 1e-3;
    double       spillAtWeight = deMinimis;
    const double deMinimusAdj  = -log(deMinimis);

    // Assume each already performed cse is occupying a registger
    //
    unsigned currentPressure = m_registerPressure;

    if (currentPressure > m_addCSEcount)
    {
        currentPressure -= m_addCSEcount;
    }
    else
    {
        currentPressure = 0;
    }

    if (currentPressure < m_localWeights->size())
    {
        spillAtWeight = (*m_localWeights)[currentPressure];
    }

    JITDUMP("Pressure count %u, pressure weight " FMT_WT "\n", currentPressure, spillAtWeight);

    // Large frame...?
    //  todo: scan all vars, not just tracked?
    //

    features[24] = deMinimusAdj + log(max(deMinimis, spillAtWeight));
}

//------------------------------------------------------------------------
// Preference: determine a preference score for this CSE
//
// Arguments:
//    cse - cse descriptor, or nullptr for the option to stop doing CSEs.
//
double CSE_HeuristicParameterized::Preference(CSEdsc* cse)
{
    double features[numParameters];
    GetFeatures(cse, features);

#ifdef DEBUG
    if (JitConfig.JitRLCSECandidateFeatures() > 0)
    {
        DumpFeatures(cse, features);
    }
#endif

    double preference = 0;
    for (int i = 0; i < numParameters; i++)
    {
        preference += features[i] * m_parameters[i];
    }

    return preference;
}

//------------------------------------------------------------------------
// StoppingPreference: determine a preference score for this stopping CSE
//
// Arguments:
//    regAvail - number of registers threshold
//
double CSE_HeuristicParameterized::StoppingPreference()
{
    double features[numParameters];
    GetFeatures(nullptr, features);

#ifdef DEBUG
    if (JitConfig.JitRLCSECandidateFeatures() > 0)
    {
        DumpFeatures(nullptr, features);
    }
#endif

    double preference = 0;
    for (int i = 0; i < numParameters; i++)
    {
        preference += features[i] * m_parameters[i];
    }

    return preference;
}

//------------------------------------------------------------------------
// ChooseGreedy: examine candidates and choose the next CSE to perform
//   via greedy policy
//
// Arguments:
//   choices -- array of choices, possibly already filled in
//   recompute -- if true, rebuild the choice array from scratch
//
// Returns:
//   Choice of CSE to perform
//
// Notes:
//   Picks the most-preferred candidate.
//   If there is a tie, picks stop, or the lowest cse index.
//
CSE_HeuristicParameterized::Choice& CSE_HeuristicParameterized::ChooseGreedy(ArrayStack<Choice>& choices,
                                                                             bool                recompute)
{
    if (recompute)
    {
        choices.Reset();
        BuildChoices(choices);
    }
    else
    {
        // Always recompute the stopping preference as this
        // reflects ambient state after each CSE.
        //
        // By convention, this is at TopRef(0).
        //
        Choice& stopping = choices.TopRef(0);
        assert(stopping.m_dsc == nullptr);
        stopping.m_preference = StoppingPreference();
    }

    // Find the maximally preferred case.
    //
    int choiceNum = 0;

    for (int i = 1; i < choices.Height(); i++)
    {
        const Choice& choice = choices.TopRef(i);

        if (choice.m_performed == true)
        {
            continue;
        }

        const Choice& bestChoice = choices.TopRef(choiceNum);

        const double delta = choice.m_preference - bestChoice.m_preference;

        bool update = false;

        if (delta > 0)
        {
            update = true;
        }
        else if (delta == 0)
        {
            if (choice.m_dsc == nullptr)
            {
                update = true;
            }
            else if ((bestChoice.m_dsc != nullptr) && (choice.m_dsc->csdIndex < bestChoice.m_dsc->csdIndex))
            {
                update = true;
            }
        }

        if (update)
        {
            choiceNum = i;
        }
    }

    RLDUMP("Greedy candidate evaluation\n");
    RLDUMPEXEC(DumpChoices(choices, choiceNum));

    return choices.TopRef(choiceNum);
}

//------------------------------------------------------------------------
// BuildChoices: fill in the choices currently available
//
//   choices - array of choices to be filled in
//
// Notes:
//    Also computes the preference for each choice.
//
void CSE_HeuristicParameterized::BuildChoices(ArrayStack<Choice>& choices)
{
    JITDUMP("Building choice array...\n");

    for (unsigned i = 0; i < m_compiler->optCSECandidateCount; i++)
    {
        CSEdsc* const dsc = sortTab[i];
        if ((dsc == nullptr) || !dsc->IsViable())
        {
            // already did this cse,
            // or the cse is not viable
            continue;
        }

        double preference = Preference(dsc);
        choices.Emplace(dsc, preference);
    }

    // Doing nothing is also an option.
    //
    const double stoppingPreference = StoppingPreference();
    choices.Emplace(nullptr, stoppingPreference);
}

#ifdef DEBUG

//------------------------------------------------------------------------
// Announce: describe heuristic in jit dump
//
void CSE_HeuristicParameterized::Announce()
{
    JITDUMP("%s parameters ", Name());
    for (int i = 0; i < numParameters; i++)
    {
        JITDUMP("%s%f", (i == 0) ? "" : ",", m_parameters[i]);
    }
    JITDUMP("\n");
}

//------------------------------------------------------------------------
// DumpMetrics: dump post-CSE metrics
//
void CSE_HeuristicParameterized::DumpMetrics()
{
    CSE_HeuristicCommon::DumpMetrics();

    // Show the parameters used.
    //
    printf(" params ");
    for (int i = 0; i < numParameters; i++)
    {
        printf("%s%f", (i == 0) ? "" : ",", m_parameters[i]);
    }
}

//------------------------------------------------------------------------
// DumpFeatures: dump feature values for a CSE candidate
//
// Arguments:
//    dsc - cse descriptor
//    features - feature vector for that candidate
//
// Notes:
//    Dumps a comma separated row of data, prefixed by method index.
//
void CSE_HeuristicParameterized::DumpFeatures(CSEdsc* dsc, double* features)
{
    printf("features,%d," FMT_CSE, m_compiler->info.compMethodSuperPMIIndex, dsc == nullptr ? 0 : dsc->csdIndex);
    for (int i = 0; i < numParameters; i++)
    {
        printf(",%f", features[i]);
    }
    printf("\n");
}

//------------------------------------------------------------------------
// DumpChoices: dump out information on current choices
//
// Arguments:
//   choices - array of choices
//   highlight - highlight this choice
//
void CSE_HeuristicParameterized::DumpChoices(ArrayStack<Choice>& choices, int highlight)
{
    for (int i = 0; i < choices.Height(); i++)
    {
        const Choice& choice = choices.TopRef(i);

        if (choice.m_performed == true)
        {
            continue;
        }

        CSEdsc* const cse = choice.m_dsc;
        const char*   msg = (i == highlight) ? "=>" : "  ";
        if (cse != nullptr)
        {
            printf("%s%2d: " FMT_CSE " preference %10.7f likelihood %10.7f\n", msg, i, cse->csdIndex,
                   choice.m_preference, choice.m_softmax);
        }
        else
        {
            printf("%s%2d: QUIT    preference %10.7f likelihood %10.7f\n", msg, i, choice.m_preference,
                   choice.m_softmax);
        }
    }
}

//------------------------------------------------------------------------
// DumpChoices: dump out information on current choices
//
// Arguments:
//   choices - array of choices
//   highlight - highlight this choice
//
void CSE_HeuristicParameterized::DumpChoices(ArrayStack<Choice>& choices, CSEdsc* highlight)
{
    for (int i = 0; i < choices.Height(); i++)
    {
        const Choice& choice = choices.TopRef(i);

        if (choice.m_performed == true)
        {
            continue;
        }

        CSEdsc* const cse = choice.m_dsc;
        const char*   msg = (cse == highlight) ? "=>" : "  ";
        if (cse != nullptr)
        {
            printf("%s%2d: " FMT_CSE " preference %10.7f likelihood %10.7f\n", msg, i, cse->csdIndex,
                   choice.m_preference, choice.m_softmax);
        }
        else
        {
            printf("%s%2d: QUIT    preference %10.7f likelihood %10.7f\n", msg, i, choice.m_preference,
                   choice.m_softmax);
        }
    }
}

#endif // DEBUG

#ifdef DEBUG

//------------------------------------------------------------------------
// CSE_HeuristicRLHook: a generic 'hook' for driving CSE decisions out of
//                      process using reinforcement learning
//
// Arguments;
//  pCompiler - compiler instance
//
// Notes:
//  This creates a hook to control CSE decisions from an external process
//  when JitRLHook=1 is set.  This will cause the JIT to emit a series of
//  feature building blocks for each CSE in the method.  Feature names for
//  these values can be found by setting JitRLHookEmitFeatureNames=1. To
//  control the CSE decisions, set JitRLHookCSEDecisions with a sequence
//  of CSE indices to apply.
//
//  This hook is only available in debug/checked builds, and does not
//  contain any machine learning code.
//
CSE_HeuristicRLHook::CSE_HeuristicRLHook(Compiler* pCompiler)
    : CSE_HeuristicCommon(pCompiler)
{
}

//------------------------------------------------------------------------
// ConsiderTree: check if this tree can be a CSE candidate
//
// Arguments:
//   tree - tree in question
//   isReturn - true if tree is part of a return statement
//
// Returns:
//    true if this tree can be a CSE
bool CSE_HeuristicRLHook::ConsiderTree(GenTree* tree, bool isReturn)
{
    return CanConsiderTree(tree, isReturn);
}

//------------------------------------------------------------------------
// ConsiderCandidates: examine candidates and perform CSEs.
// This simply defers to the JitRLHookCSEDecisions config value.
//
void CSE_HeuristicRLHook::ConsiderCandidates()
{
    if (JitConfig.JitRLHookCSEDecisions() != nullptr)
    {
        ConfigIntArray JitRLHookCSEDecisions;
        JitRLHookCSEDecisions.EnsureInit(JitConfig.JitRLHookCSEDecisions());

        unsigned cnt = m_compiler->optCSECandidateCount;
        for (unsigned i = 0; i < JitRLHookCSEDecisions.GetLength(); i++)
        {
            const int index = JitRLHookCSEDecisions.GetData()[i];
            if ((index < 0) || (index >= (int)cnt))
            {
                JITDUMP("Invalid candidate number %d\n", index + 1);
                continue;
            }

            CSEdsc* const dsc = m_compiler->optCSEtab[index];
            if (!dsc->IsViable())
            {
                JITDUMP("Abandoned " FMT_CSE " -- not viable\n", dsc->csdIndex);
                continue;
            }

            const int     attempt = m_compiler->optCSEattempt++;
            CSE_Candidate candidate(dsc);

            JITDUMP("\nRLHook attempting " FMT_CSE "\n", candidate.CseIndex());
            JITDUMP("CSE Expression : \n");
            JITDUMPEXEC(m_compiler->gtDispTree(candidate.Expr()));
            JITDUMP("\n");

            PerformCSE(&candidate);
            madeChanges = true;
        }
    }
}

//------------------------------------------------------------------------
// DumpMetrics: write out features for each CSE candidate
// Format:
//   featureNames <comma separated list of feature names>
//   features #<CSE index>,<comma separated list of feature values>
//   seq <comma separated list of CSE indices>
//
// Notes:
//   featureNames are emitted only if JitRLHookEmitFeatureNames is set.
//   features are 0 indexed, and the index is the first value, following #.
//   seq is a comma separated list of CSE indices that were applied, or
//      omitted if none were selected
//
void CSE_HeuristicRLHook::DumpMetrics()
{
    // Feature names, if requested
    if (JitConfig.JitRLHookEmitFeatureNames() > 0)
    {
        printf(" featureNames ");
        for (int i = 0; i < maxFeatures; i++)
        {
            printf("%s%s", (i == 0) ? "" : ",", s_featureNameAndType[i]);
        }
    }

    // features
    for (unsigned i = 0; i < m_compiler->optCSECandidateCount; i++)
    {
        CSEdsc* const cse = m_compiler->optCSEtab[i];

        int features[maxFeatures];
        GetFeatures(cse, features);

        printf(" features #%i", cse->csdIndex);
        for (int j = 0; j < maxFeatures; j++)
        {
            printf(",%d", features[j]);
        }
    }

    // The selected sequence of CSEs that were applied
    if (JitConfig.JitRLHookCSEDecisions() != nullptr)
    {
        ConfigIntArray JitRLHookCSEDecisions;
        JitRLHookCSEDecisions.EnsureInit(JitConfig.JitRLHookCSEDecisions());

        if (JitRLHookCSEDecisions.GetLength() > 0)
        {
            printf(" seq ");
            for (unsigned i = 0; i < JitRLHookCSEDecisions.GetLength(); i++)
            {
                printf("%s%d", (i == 0) ? "" : ",", JitRLHookCSEDecisions.GetData()[i]);
            }
        }
    }
}

//------------------------------------------------------------------------
// GetFeatures: extract features for this CSE
// Arguments:
//   cse - cse descriptor
//   features - array to fill in with feature values, this must be of length
//              maxFeatures or greater
//
// Notes:
//   Features are intended to be building blocks of "real" features that
//   are further defined and refined in the machine learning model.  That
//   means that each "feature" here is a simple value and not a composite
//   of multiple values.
//
//   Features do not need to be stable across builds, they can be changed,
//   added, or removed.  However, the corresponding code needs to be updated
//   to match: src/coreclr/scripts/cse_ml/jitml/method_context.py
//   See src/coreclr/scripts/cse_ml/README.md for more information.
//
void CSE_HeuristicRLHook::GetFeatures(CSEdsc* cse, int* features)
{
    assert(cse != nullptr);
    assert(features != nullptr);
    CSE_Candidate candidate(cse);

    int enregCount = 0;

    for (unsigned trackedIndex = 0; trackedIndex < m_compiler->lvaTrackedCount; trackedIndex++)
    {
        LclVarDsc* varDsc = m_compiler->lvaGetDescByTrackedIndex(trackedIndex);
        var_types  varTyp = varDsc->TypeGet();

        // Locals with no references aren't enregistered
        if (varDsc->lvRefCnt() == 0)
        {
            continue;
        }

        // Some LclVars always have stack homes
        if (varDsc->lvDoNotEnregister)
        {
            continue;
        }

        if (!varTypeIsFloating(varTyp))
        {
            enregCount++;

#ifndef TARGET_64BIT
            if (varTyp == TYP_LONG)
            {
                enregCount++; // on 32-bit targets longs use two registers
            }
#endif // TARGET_64BIT
        }
    }

    const unsigned numBBs            = m_compiler->fgBBcount;
    bool           isMakeCse         = false;
    unsigned       minPostorderNum   = numBBs;
    unsigned       maxPostorderNum   = 0;
    BasicBlock*    minPostorderBlock = nullptr;
    BasicBlock*    maxPostorderBlock = nullptr;
    for (treeStmtLst* treeList = &cse->csdTreeList; treeList != nullptr; treeList = treeList->tslNext)
    {
        BasicBlock* const treeBlock    = treeList->tslBlock;
        unsigned          postorderNum = treeBlock->bbPostorderNum;
        if (postorderNum < minPostorderNum)
        {
            minPostorderNum   = postorderNum;
            minPostorderBlock = treeBlock;
        }

        if (postorderNum > maxPostorderNum)
        {
            maxPostorderNum   = postorderNum;
            maxPostorderBlock = treeBlock;
        }

        isMakeCse |= ((treeList->tslTree->gtFlags & GTF_MAKE_CSE) != 0);
    }

    const unsigned blockSpread = maxPostorderNum - minPostorderNum;

    int type = rlHookTypeOther;

    if (candidate.Expr()->TypeIs(TYP_INT))
    {
        type = rlHookTypeInt;
    }
    else if (candidate.Expr()->TypeIs(TYP_LONG))
    {
        type = rlHookTypeLong;
    }
    else if (candidate.Expr()->TypeIs(TYP_FLOAT))
    {
        type = rlHookTypeFloat;
    }
    else if (candidate.Expr()->TypeIs(TYP_DOUBLE))
    {
        type = rlHookTypeDouble;
    }
    else if (candidate.Expr()->TypeIs(TYP_STRUCT))
    {
        type = rlHookTypeStruct;
    }
    else if (varTypeIsSIMD(candidate.Expr()->TypeGet()))
    {
        type = rlHookTypeSimd;
    }

    int i         = 0;
    features[i++] = type;
    features[i++] = cse->IsViable() ? 1 : 0;
    features[i++] = cse->csdLiveAcrossCall ? 1 : 0;
    features[i++] = cse->csdTreeList.tslTree->OperIsConst() ? 1 : 0;
    features[i++] = cse->csdIsSharedConst ? 1 : 0;
    features[i++] = isMakeCse ? 1 : 0;
    features[i++] = ((cse->csdTreeList.tslTree->gtFlags & GTF_CALL) != 0) ? 1 : 0;
    features[i++] = cse->csdTreeList.tslTree->OperIs(GT_ADD, GT_NOT, GT_MUL, GT_LSH) ? 1 : 0;
    features[i++] = cse->csdTreeList.tslTree->GetCostEx();
    features[i++] = cse->csdTreeList.tslTree->GetCostSz();
    features[i++] = cse->csdUseCount;
    features[i++] = cse->csdDefCount;
    features[i++] = (int)cse->csdUseWtCnt;
    features[i++] = (int)cse->csdDefWtCnt;
    features[i++] = cse->numDistinctLocals;
    features[i++] = cse->numLocalOccurrences;
    features[i++] = numBBs;
    features[i++] = blockSpread;
    features[i++] = enregCount;

    assert(i <= maxFeatures);

    for (; i < maxFeatures; i++)
    {
        features[i] = 0;
    }
}

// These need to match the features above, and match the field name of MethodContext
// in src/coreclr/scripts/cse_ml/jitml/method_context.py
const char* const CSE_HeuristicRLHook::s_featureNameAndType[] = {
    "type",         "viable",       "live_across_call", "const",
    "shared_const", "make_cse",     "has_call",         "containable",
    "cost_ex",      "cost_sz",      "use_count",        "def_count",
    "use_wt_cnt",   "def_wt_cnt",   "distinct_locals",  "local_occurrences",
    "bb_count",     "block_spread", "enreg_count",
};

//------------------------------------------------------------------------
// CSE_HeuristicRL: construct RL CSE heuristic
//
// Arguments;
//  pCompiler - compiler instance
//
// Notes:
//  This creates the RL CSE heuristic, selected when JitRLCSE is set.
//  It has 3 modes of operation:
//
//  (1) Stochastic (default) softmax policy, governed by a parameter vector.
//      * JitRLCSE specifies the initial parameter values.
//        Missing values default to zero, extra values are ignored.
//      * JitRandomCSE can be used to supply salt for the RNG.
//  (2) Update: replay a sequence with known rewards, and compute updated
//      parameters based on stochastic gradient ascent
//      * JitReplayCSE specifies the sequence
//      * JitReplayCSEReward the rewards per step (actor-critic style)
//  (3) Greedy:
//      Enable via JitRLCSEGreedy=1.
//      Uses parameters from JitRLCSE to drive a deterministic greedy policy
//
CSE_HeuristicRL::CSE_HeuristicRL(Compiler* pCompiler)
    : CSE_HeuristicParameterized(pCompiler)
    , m_alpha(0.0)
    , m_updateParameters(false)
    , m_greedy(false)
{
    // Set up the random state
    //
    m_cseRNG.Init(m_compiler->info.compMethodHash() ^ JitConfig.JitRandomCSE());

    // Parameters
    //
    ConfigDoubleArray initialParameters;
    initialParameters.EnsureInit(JitConfig.JitRLCSE());
    const unsigned initialParamLength = initialParameters.GetLength();

    for (unsigned i = 0; (i < initialParamLength) && (i < numParameters); i++)
    {
        m_parameters[i] = initialParameters.GetData()[i];
    }

    if (numParameters > initialParamLength)
    {
        JITDUMP("Too few parameters (expected %d), trailing will be zero\n", numParameters);
        for (unsigned i = initialParamLength; i < numParameters; i++)
        {
            m_parameters[i] = 0;
        }
    }
    else if (numParameters < initialParamLength)
    {
        JITDUMP("Too many parameters (expected %d), trailing will be ignored\n", numParameters);
    }

    // Policy sub-behavior: explore / update / greedy
    //
    // We may be given a prior sequence and perf score to use to
    // update the parameters .... if so, we will replay same sequence of CSEs
    // (like the replay policy) and update the parameters via the policy
    // gradient algorithm.
    //
    // For updates:
    //
    // m_alpha controls the "step size" or learning rate; when we want to adjust
    // the parameters we only partially move them towards the gradient indicated values.
    //
    // m_rewards describes the reward associated with each step.
    //
    // This "two-pass" technique (first run the current policy and, obtain the perf score
    // and CSE sequence, then rerun with the same sequence and update the policy
    // parameters) ensures all the policy model logic is within the
    // JIT, so the preference computation and its gradient can be kept in sync.
    //
    if ((JitConfig.JitReplayCSE() != nullptr) && (JitConfig.JitReplayCSEReward() != nullptr))
    {
        m_updateParameters = true;

        // Reward
        //
        ConfigDoubleArray rewards;
        rewards.EnsureInit(JitConfig.JitReplayCSEReward());
        const unsigned rewardsLength = rewards.GetLength();

        for (unsigned i = 0; (i < rewardsLength) && (i < maxSteps); i++)
        {
            m_rewards[i] = rewards.GetData()[i];
        }

        for (unsigned i = rewardsLength; i < maxSteps; i++)
        {
            m_rewards[i] = 0;
        }

        // Alpha
        //
        if (JitConfig.JitRLCSEAlpha() != nullptr)
        {
            ConfigDoubleArray JitRLCSEAlphaArray;
            JitRLCSEAlphaArray.EnsureInit(JitConfig.JitRLCSEAlpha());
            m_alpha = JitRLCSEAlphaArray.GetData()[0];
        }
        else
        {
            m_alpha = 0.001;
        }
    }
    else if (JitConfig.JitRLCSEGreedy() > 0)
    {
        m_greedy = true;
    }

    CompAllocator allocator = m_compiler->getAllocator(CMK_CSE);
    m_baseLikelihoods       = new (allocator) jitstd::vector<double>(allocator);
    m_features              = new (allocator) jitstd::vector<char*>(allocator);
}

//------------------------------------------------------------------------
// Name: name this jit heuristic
//
// Returns:
//   descriptive name string
//
const char* CSE_HeuristicRL::Name() const
{
    if (m_updateParameters)
    {
        return "RL Policy Gradient Update";
    }
    else
    {
        return "RL Policy Gradient Stochastic";
    }
}

//------------------------------------------------------------------------
// Announce: describe heuristic in jit dump
//
void CSE_HeuristicRL::Announce()
{
    JITDUMP("%s salt %d parameters ", Name(), JitConfig.JitRandomCSE());
    for (int i = 0; i < numParameters; i++)
    {
        JITDUMP("%s%f", (i == 0) ? "" : ",", m_parameters[i]);
    }
    JITDUMP("\n");

    if (m_updateParameters)
    {
        JITDUMP("Operating in update mode with sequence %s, rewards %s, and alpha %f\n", JitConfig.JitReplayCSE(),
                JitConfig.JitReplayCSEReward(), m_alpha);
    }
}

//------------------------------------------------------------------------
// DumpMetrics: dump post-CSE metrics
//
void CSE_HeuristicRL::DumpMetrics()
{
    CSE_HeuristicParameterized::DumpMetrics();

    if (m_updateParameters)
    {
        // For update, dump the new parameter values
        //
        printf(" updatedparams ");
        for (int i = 0; i < numParameters; i++)
        {
            printf("%s%f", (i == 0) ? "" : ",", m_parameters[i]);
        }

        if (JitConfig.JitRLCSECandidateFeatures() > 0)
        {
            bool first = true;
            printf(", features ");
            for (char* f : *m_features)
            {
                printf("%s%s", first ? "" : ",", f);
                first = false;
            }
        }
    }
    else if (m_greedy)
    {
        // handled by base class
    }
    else
    {
        // For evaluation, dump likelihood of the choices made
        //
        printf(" likelihoods ");
        bool first = true;
        for (double d : *m_likelihoods)
        {
            printf("%s%.3f", first ? "" : ",", d);
            first = false;
        }

        // For evaluation, dump initial likelihood each choice
        //
        printf(" baseLikelihoods ");
        first = true;
        for (double d : *m_baseLikelihoods)
        {
            printf("%s%.3f", first ? "" : ",", d);
            first = false;
        }
    }
}

//------------------------------------------------------------------------
// ConsiderTree: check if this tree can be a CSE candidate
//
// Arguments:
//   tree - tree in question
//   isReturn - true if tree is part of a return statement
//
// Returns:
//    true if this tree can be a CSE candidate
//
bool CSE_HeuristicRL::ConsiderTree(GenTree* tree, bool isReturn)
{
    return CanConsiderTree(tree, isReturn);
}

//------------------------------------------------------------------------
// ConsiderCandidates: examine candidates and perform CSEs.
//
void CSE_HeuristicRL::ConsiderCandidates()
{
    const int numCandidates = m_compiler->optCSECandidateCount;
    sortTab                 = new (m_compiler, CMK_CSE) CSEdsc*[numCandidates];
    sortSiz                 = numCandidates * sizeof(*sortTab);
    memcpy(sortTab, m_compiler->optCSEtab, sortSiz);

    // Capture distribution of enregisterable local var weights.
    //
    CaptureLocalWeights();

    if (m_updateParameters)
    {
        UpdateParameters();
        return;
    }
    else if (m_greedy)
    {
        GreedyPolicy();
        return;
    }
    else
    {
        SoftmaxPolicy();
    }
}

//------------------------------------------------------------------------
// SoftmaxPolicy: use a randomized softmax policy
//
// Notes:
//   This converts preferences to likelihoods using softmax, and then
//   randomly selects a candidate proportional to its likelihood.
//
void CSE_HeuristicRL::SoftmaxPolicy()
{
    if (m_verbose)
    {
        printf("RL using softmax policy\n");
    }

    // Number of choices is num candidates + 1, since
    // early stopping is also a choice.
    //
    const int          numCandidates = m_compiler->optCSECandidateCount;
    ArrayStack<Choice> choices(m_compiler->getAllocator(CMK_CSE), numCandidates + 1);
    bool               first = true;

    while (true)
    {
        Choice& choice = ChooseSoftmax(choices);

        if (first)
        {
            for (Choice& option : choices.TopDownOrder())
            {
                if (option.m_dsc == nullptr)
                {
                    m_baseLikelihoods->push_back(0);
                }
                else
                {
                    m_baseLikelihoods->push_back(option.m_dsc->csdIndex);
                }
                m_baseLikelihoods->push_back(option.m_softmax);
            }
            first = false;
        }

        CSEdsc* const dsc = choice.m_dsc;

        if (dsc == nullptr)
        {
            m_likelihoods->push_back(choice.m_softmax);
            break;
        }

        // purge this CSE from sortTab so we won't choose it again
        //
        assert(sortTab[dsc->csdIndex - 1] == dsc);
        sortTab[dsc->csdIndex - 1] = nullptr;

        // ChooseCSE should only choose viable options
        //
        assert(dsc->IsViable());

        CSE_Candidate candidate(dsc);

        if (m_verbose)
        {
            printf("\nRL attempting " FMT_CSE "\n", candidate.CseIndex());
        }

        JITDUMP("CSE Expression : \n");
        JITDUMPEXEC(m_compiler->gtDispTree(candidate.Expr()));
        JITDUMP("\n");

        PerformCSE(&candidate);
        madeChanges = true;
        m_likelihoods->push_back(choice.m_softmax);
    }

    return;
}

//------------------------------------------------------------------------
// ChooseSoftmax: examine candidates and choose the next CSE to perform
//   via softmax
//
// Returns:
//   Choice of CSE to perform
//
// Notes:
//   This is a softmax policy, meaning that there is some randomness
//   associated with choices it makes.
//
//   Each candidate is given a preference score; these are converted into
//   "spans" in the [0..1] range via softmax, and then a random value
//   is generated in [0..1] and we choose the candidate whose range contains
//   this value.
//
//   For example if there are 3 candidates with scores 1,0, 2.0, and 0.3,
//   the softmax sum is e^1.0 + e^2.0 + e^0.3 = 2.78 + 7.39 + 1.35 = 11.52,
//   and so the spans are 0.24, 0.64, 0.12 (note they sum to 1.0).
//
//   So if the random value is in [0.00, 0.24) we choose candidate 1;
//      if the random value is in [0.24, 0.88) we choose candidate 2;
//      else we choose candidate 3;
//
CSE_HeuristicRL::Choice& CSE_HeuristicRL::ChooseSoftmax(ArrayStack<Choice>& choices)
{
    choices.Reset();
    BuildChoices(choices);

    // Compute softmax likelihoods
    //
    Softmax(choices);

    // Generate a random number and choose the CSE to perform.
    //
    double randomFactor = m_cseRNG.NextDouble();
    double softmaxSum   = 0;
    int    choiceNum    = 0;
    for (int i = 0; i < choices.Height(); i++)
    {
        softmaxSum += choices.TopRef(i).m_softmax;

        if (randomFactor < softmaxSum)
        {
            choiceNum = i;
            break;
        }
    }

    if (m_verbose)
    {
        printf("Current candidate evaluation, rng is %f\n", randomFactor);
        DumpChoices(choices, choiceNum);
    }

    return choices.TopRef(choiceNum);
}

//------------------------------------------------------------------------
// Softmax: fill in likelihoods for each choice vis softmax
//
// Arguments:
//   choices - array of choices
//
// Notes:
//
//   Each choice has already been given a preference score.
//   These are converted into likelihoods in the [0..1] range via softmax,
//   where the sum across all choices is 1.0.
//
//   For each choice i, softmax(i) = e^preference(i) / sum_k (e^preference(k))
//
//   For example if there are 3 choices with preferences 1,0, 2.0, and 0.3,
//   the softmax sum is e^1.0 + e^2.0 + e^0.3 = 2.78 + 7.39 + 1.35 = 11.52,
//   and so the likelihoods are 0.24, 0.64, 0.12 (note they sum to 1.0).
//
void CSE_HeuristicRL::Softmax(ArrayStack<Choice>& choices)
{
    // Determine likelihood via softmax.
    //
    double softmaxSum = 0;
    for (Choice& choice : choices.TopDownOrder())
    {
        double softmax   = exp(choice.m_preference);
        choice.m_softmax = softmax;
        softmaxSum += softmax;
    }

    // Normalize each choice's softmax likelihood
    //
    for (Choice& choice : choices.TopDownOrder())
    {
        choice.m_softmax /= softmaxSum;
    }
}

//------------------------------------------------------------------------
// UpdateParameters: Replay an existing CSE sequence with known reward,
//   and update the model parameters via the policy gradient.
//
void CSE_HeuristicRL::UpdateParameters()
{
    const unsigned n = m_compiler->optCSECandidateCount;

    if (n == 0)
    {
        // No candidates, nothing to update.
        return;
    }

    ArrayStack<Choice> choices(m_compiler->getAllocator(CMK_CSE));
    ConfigIntArray     JitReplayCSEArray;
    JitReplayCSEArray.EnsureInit(JitConfig.JitReplayCSE());

    // We have an undiscounted reward, so it applies equally
    // to all steps in the computation.
    //
    if (m_verbose)
    {
        printf("Updating parameters with sequence ");
        JitReplayCSEArray.Dump();
        printf(" alpha " FMT_WT " and rewards ", m_alpha);
        for (unsigned int i = 0; i < JitReplayCSEArray.GetLength(); i++)
        {
            printf("%s%7.4f", (i == 0 ? "" : ","), m_rewards[i]);
        }
        printf("\n");
    }

    // We need to evaluate likelihoods based on the current parameters
    // so we save up the accumulated upates here.
    double parameterDelta[numParameters];
    for (int i = 0; i < numParameters; i++)
    {
        parameterDelta[i] = 0;
    }

    const unsigned nSteps = JitReplayCSEArray.GetLength();
    unsigned       i      = 0;

    for (; i < nSteps; i++)
    {
        const int candNumber = JitReplayCSEArray.GetData()[i];

        // CSE "0" means stop.
        //
        if (candNumber == 0)
        {
            break;
        }

        // optCSEtab is 0-based; candidate numbers are 1-based
        //
        const int index = candNumber - 1;

        if ((index < 0) || (index >= (int)n))
        {
            JITDUMP("Invalid candidate number %d\n", index + 1);
            continue;
        }

        // Re-evaluate the available options.
        //
        choices.Reset();
        BuildChoices(choices);
        Softmax(choices);

        const int     attempt = m_compiler->optCSEattempt++;
        CSEdsc* const dsc     = sortTab[index];

        // purge this CSE so we don't consider it again when
        // building choices
        //
        assert(sortTab[dsc->csdIndex - 1] == dsc);
        sortTab[dsc->csdIndex - 1] = nullptr;
        if (!dsc->IsViable())
        {
            // If we are replaying an off-policy sequence
            // it may contain non-viable candidates.
            // Ignore them.
            continue;
        }

        // We are actually going to do this CSE since
        // we want the state to evolve as it did originally
        //
        CSE_Candidate candidate(dsc);

        if (m_verbose)
        {
            printf("\nRL Update attempting " FMT_CSE "\n", candidate.CseIndex());
        }

        JITDUMP("CSE Expression : \n");
        JITDUMPEXEC(m_compiler->gtDispTree(candidate.Expr()));
        JITDUMP("\n");

        // Compute the parameter update impact from this step
        // and add it to the net delta.
        //
        UpdateParametersStep(dsc, choices, m_rewards[i], parameterDelta);

        // Actually do the cse, since subsequent step updates
        // possibly can observe changes to the method caused by this CSE.
        //
        PerformCSE(&candidate);
        madeChanges = true;
    }

    // If we did not exhaust all choices (we stopped early) we need one
    // last parameter update.
    //
    choices.Reset();
    BuildChoices(choices);

    // See if there are any non-
    // then there is an option left besides stopping.
    //
    int undoneCSEs = choices.Height() - 1;
    if (undoneCSEs > 0)
    {
        if (m_verbose)
        {
            printf("\nRL Update stopping early (%d CSEs done, %d CSEs left undone)\n", i, undoneCSEs);
        }

        Softmax(choices);
        // nullptr here means "stopping"
        UpdateParametersStep(nullptr, choices, m_rewards[i], parameterDelta);
    }

    // Update the parameters to include the computed delta
    //
    for (int i = 0; i < numParameters; i++)
    {
        m_parameters[i] += parameterDelta[i];
    }
}

//------------------------------------------------------------------------
// UpdateParametersStep: perform parameter update for this step in
//   the CSE sequence
//
// Arguments;
//   dsc -- cse to perform (nullptr if stopping)
//   choices -- alternatives available, with preference and softmax computed
//   reward -- reward for this step
//   delta -- accumulated change to the parameters (in, out)
//
// Notes:
//   modifies delta to include the adjustments due to this
//   choice, with indicated reward (higher better).
//
//   Takes into account both the likelihood of the choice and the magnitude
//   of reward, briefly:
//   - likely   choices and good rewards are strongly encouraged
//   - unlikely choices and good rewards are mildly   encouraged
//   - unlikely choices and bad  rewards are mildly   discouraged
//   - likely   choices and bad  rewards are strongly discouraged
//
void CSE_HeuristicRL::UpdateParametersStep(CSEdsc* dsc, ArrayStack<Choice>& choices, double reward, double* delta)
{
    // Since this is an "on-policy" process, the dsc
    // should be among the possible choices.
    //
    // Eventually (with a well-trained policy) the current choice will
    // be (one of) the strongly preferred choice(s), if this is an optimal sequence.
    //
    Choice* const currentChoice = FindChoice(dsc, choices);
    if (m_verbose)
    {
        DumpChoices(choices, dsc);
        printf("Reward: %7.4f\n", reward);
    }

    // Compute the parameter update...
    //
    double currentFeatures[numParameters];
    GetFeatures(dsc, currentFeatures);

    double adjustment[numParameters];
    for (int i = 0; i < numParameters; i++)
    {
        adjustment[i] = 0;
    }

    for (Choice& choice : choices.TopDownOrder())
    {
        double choiceFeatures[numParameters];
        GetFeatures(choice.m_dsc, choiceFeatures);
        double softmax = choice.m_softmax;

        for (int i = 0; i < numParameters; i++)
        {
            adjustment[i] += softmax * choiceFeatures[i];
        }
    }

    double gradient[numParameters];
    for (int i = 0; i < numParameters; i++)
    {
        gradient[i] = currentFeatures[i] - adjustment[i];
    }

    double newDelta[numParameters];
    for (int i = 0; i < numParameters; i++)
    {
        // Todo: discount?
        newDelta[i] = m_alpha * reward * gradient[i];
    }

    if (m_verbose)
    {
        printf("Feat   OldDelta     Feature  Adjustment    Gradient   StepDelta   NewDelta\n");

        for (int i = 0; i < numParameters; i++)
        {
            printf("%4d  %10.7f  %10.7f  %10.7f  %10.7f  %10.7f %10.7f\n", i, delta[i], currentFeatures[i],
                   adjustment[i], gradient[i], newDelta[i], newDelta[i] + delta[i]);
        }
    }

    for (int i = 0; i < numParameters; i++)
    {
        delta[i] += newDelta[i];
    }
}

//------------------------------------------------------------------------
// FindChoice: Find the choice info for a particular CSE.
//
// Arguments:
//   dsc -- cse to search for
//   choices -- choice array to search
//
// Returns:
//   indicated choice, or nullptr
//
CSE_HeuristicRL::Choice* CSE_HeuristicRL::FindChoice(CSEdsc* dsc, ArrayStack<Choice>& choices)
{
    for (Choice& choice : choices.TopDownOrder())
    {
        if (choice.m_dsc == dsc)
        {
            return &choice;
        }
    }
    return nullptr;
}

#endif // DEBUG

//------------------------------------------------------------------------
// CSE_Heuristic: construct standard CSE heuristic
//
// Arguments;
//  pCompiler - compiler instance
//
// Notes:
//  This creates the standard CSE heuristic.
//
CSE_Heuristic::CSE_Heuristic(Compiler* pCompiler)
    : CSE_HeuristicCommon(pCompiler)
    , aggressiveRefCnt(0)
    , moderateRefCnt(0)
    , enregCountInt(0)
    , enregCountFlt(0)
    , enregCountMsk(0)
{
}

//------------------------------------------------------------------------
// ConsiderTree: check if this tree can be a CSE candidate
//
// Arguments:
//   tree - tree in question
//   isReturn - true if tree is part of a return statement
//
// Returns:
//    true if this tree can be a CSE candidate
//
bool CSE_Heuristic::ConsiderTree(GenTree* tree, bool isReturn)
{
    return CanConsiderTree(tree, isReturn);
}

//------------------------------------------------------------------------
// GetRegisterBudget: Get the tracked demand and register counts for a type.
//
// Arguments:
//    type - type of an enregisterable local or CSE
//
// Returns:
//    A reference to the register class's demand and its target-specific limits.
//
CSE_Heuristic::RegisterBudget CSE_Heuristic::GetRegisterBudget(var_types type)
{
    if (varTypeUsesIntReg(type))
    {
        return {enregCountInt, CNT_CALLEE_ENREG_FOR_CSE, CNT_CALLEE_TRASH_FOR_CSE};
    }
    if (varTypeUsesMaskReg(type))
    {
        return {enregCountMsk, CNT_CALLEE_ENREG_MASK_FOR_CSE, CNT_CALLEE_TRASH_MASK_FOR_CSE};
    }
    assert(varTypeUsesFloatReg(type));
    return {enregCountFlt, CNT_CALLEE_ENREG_FLOAT_FOR_CSE, CNT_CALLEE_TRASH_FLOAT_FOR_CSE};
}

//------------------------------------------------------------------------
// Initialize: Estimate the reference count cutoffs for register allocation.
//
void CSE_Heuristic::Initialize()
{
    // The first local beyond each register budget sets the corresponding
    // weighted reference count cutoff. For example, on Windows x64 the
    // integer limits are normally 12 (aggressive) and 38 (moderate).
    for (unsigned index = 0; index < m_compiler->lvaTrackedCount; index++)
    {
        LclVarDsc* local = m_compiler->lvaGetDescByTrackedIndex(index);
        if ((local->lvRefCnt() == 0) || local->lvDoNotEnregister)
        {
            continue;
        }

        const var_types type = local->TypeGet();
        RegisterBudget  regs = GetRegisterBudget(type);
        regs.demand += varTypeIsMultiReg(type) ? 2 : 1;

        if ((aggressiveRefCnt == 0) && (regs.demand > regs.AggressiveLimit()))
        {
            aggressiveRefCnt = local->lvRefCntWtd() + BB_UNITY_WEIGHT;
        }
        if ((moderateRefCnt == 0) && (regs.demand > regs.ModerateLimit()))
        {
            moderateRefCnt = local->lvRefCntWtd() + (BB_UNITY_WEIGHT / 2);
        }
    }

    aggressiveRefCnt = max(BB_UNITY_WEIGHT / 2, aggressiveRefCnt);
    moderateRefCnt   = max(BB_UNITY_WEIGHT, moderateRefCnt);

    // AdjustHeuristic raises the cutoffs as we introduce temps that span calls.
    // Keep the original estimate for candidates that do not need to survive a call.
    initialAggressiveRefCnt = aggressiveRefCnt;
    initialModerateRefCnt   = moderateRefCnt;

#ifdef DEBUG
    if (m_compiler->verbose)
    {
        printf("\n");
        printf("Aggressive CSE Promotion cutoff is %f\n", aggressiveRefCnt);
        printf("Moderate CSE Promotion cutoff is %f\n", moderateRefCnt);
        printf("enregCountInt is %u\n", enregCountInt);
        printf("enregCountFlt is %u\n", enregCountFlt);
        printf("enregCountMsk is %u\n", enregCountMsk);
    }
#endif
}

//------------------------------------------------------------------------
// SortCandidates: standard heuristic candidate sort
//
// Notes:
//  Copies candidates to the sorted table, and then sorts (ranks) them from
//  most appealing to least appealing, based on heuristic criteria.
//
void CSE_Heuristic::SortCandidates()
{
    /* Create an expression table sorted by decreasing cost */
    sortTab = new (m_compiler, CMK_CSE) CSEdsc*[m_compiler->optCSECandidateCount];

    sortSiz = m_compiler->optCSECandidateCount * sizeof(*sortTab);
    memcpy(sortTab, m_compiler->optCSEtab, sortSiz);

    jitstd::sort(sortTab, sortTab + m_compiler->optCSECandidateCount, Compiler::optCSEcostCmpEx());

#ifdef DEBUG
    if (m_compiler->verbose)
    {
        printf("\nSorted CSE candidates:\n");
        /* Print out the CSE candidates */
        for (unsigned cnt = 0; cnt < m_compiler->optCSECandidateCount; cnt++)
        {
            CSEdsc*  dsc  = sortTab[cnt];
            GenTree* expr = dsc->csdTreeList.tslTree;

            const weight_t def  = dsc->csdDefWtCnt;
            const weight_t use  = dsc->csdUseWtCnt;
            const unsigned cost = expr->GetCostEx();

            if (!Compiler::Is_Shared_Const_CSE(dsc->csdHashKey))
            {
                printf(FMT_CSE ", {$%-3zx, $%-3x} useCnt=%d: [def=%3f, use=%3f, cost=%3u%s]\n        :: ",
                       dsc->csdIndex, dsc->csdHashKey, dsc->defExcSetPromise, dsc->csdUseCount, def, use, cost,
                       dsc->csdLiveAcrossCall ? ", call" : "      ");
            }
            else
            {
                size_t kVal = Compiler::Decode_Shared_Const_CSE_Value(dsc->csdHashKey);
                printf(FMT_CSE ", {K_%zx} useCnt=%d: [def=%3f, use=%3f, cost=%3u%s]\n        :: ", dsc->csdIndex,
                       (size_t)dspPtr(kVal), dsc->csdUseCount, def, use, cost,
                       dsc->csdLiveAcrossCall ? ", call" : "      ");
            }

            m_compiler->gtDispTree(expr, nullptr, nullptr, true);
        }
        printf("\n");
    }
#endif // DEBUG
}

//------------------------------------------------------------------------
// GetCSEInputLocal: Find the register input under an optional integer cast
// and constant scale. Stop at any operation with another variable input.
//
// Arguments:
//    operand - operand of a CSE occurrence, or nullptr for an absent operand
//    result  - CSE result that would replace the input
//
// Returns:
//    A single-register local in the same register class as the result, or nullptr.
//
static GenTreeLclVar* GetCSEInputLocal(GenTree* operand, GenTree* result)
{
    if (operand == nullptr)
    {
        return nullptr;
    }

    if (operand->OperIs(GT_LSH) && operand->gtGetOp2()->IsCnsIntOrI())
    {
        operand = operand->gtGetOp1();
    }
    if (operand->OperIs(GT_CAST) && !operand->gtOverflow() && varTypeIsIntegral(operand) &&
        varTypeIsIntegral(operand->AsCast()->CastOp()))
    {
        operand = operand->AsCast()->CastOp();
    }
    if (!operand->OperIs(GT_LCL_VAR) || !varTypeIsEnregisterable(operand) || !varTypeIsSingleReg(operand) ||
        !varTypeUsesSameRegType(operand, result))
    {
        return nullptr;
    }
    return operand->AsLclVar();
}

//------------------------------------------------------------------------
// CSECost: Separate the work eliminated at uses from the cost of
// materializing the temporary and keeping an additional value live.
//
struct CSECost
{
    weight_t removed     = 0;
    weight_t capture     = 0;
    weight_t reads       = 0;
    weight_t pressure    = 0;
    weight_t reloads     = 0;
    unsigned sizeSavings = 0;

    // Charge maxSpillCost once the weight of uses competing for preserved
    // registers reaches spillWeight. Charge proportionally below it.
    weight_t maxSpillCost = 0;
    weight_t spillWeight  = 0;

    weight_t WithCSE() const
    {
        return capture + reads + pressure + reloads;
    }
};

//------------------------------------------------------------------------
// EstimateCSECost: Price all active occurrences. An existing input lifetime
// can cover the temporary even if the allocator chooses a different register.
// Materialization at an endpoint is a separate question.
//
// Arguments:
//    compiler      - compiler for the current method
//    candidate     - CSE candidate being priced
//    canEnregister - whether the result type can be enregistered
//    defCost       - initial cost of capturing the result at a definition
//    useCost       - initial cost of reading the temporary at a use
//    preserved     - registers that can preserve the entire value across a call
//
// Returns:
//    The work removed at uses, estimated costs of the temporary and code size savings.
//
static CSECost EstimateCSECost(Compiler*      compiler,
                               CSE_Candidate* candidate,
                               bool           canEnregister,
                               unsigned       defCost,
                               unsigned       useCost,
                               unsigned       preserved)
{
    CSEdsc*        dsc         = candidate->CseDsc();
    GenTree*       expr        = candidate->Expr();
    const weight_t defWeight   = candidate->DefCount();
    weight_t       useWeight   = candidate->UseCount();
    const bool     crossesCall = candidate->LiveAcrossCall();
    const bool     singleDef   = dsc->csdDefCount == 1;
    const bool     singleUse   = dsc->csdUseCount == 1;

    // A native temporary can reuse the register of a dying input or
    // displace another live value. A Wasm local has its own virtual register.
    const bool usesPhysicalRegister = HAS_FIXED_REGISTER_SET && canEnregister;
    const bool hasPressure          = usesPhysicalRegister && (useCost > 1);
    const bool canShareAcrossCall =
        usesPhysicalRegister && crossesCall && singleDef && singleUse && (useWeight >= defWeight);

    // On load/store targets a load or a multi-instruction literal already
    // produces a register value. Only credit results that fit one register.
    const bool loadStoreResult       = CPU_LOAD_STORE_ARCH && usesPhysicalRegister && varTypeIsSingleReg(expr);
    const bool priceCallFreeLifetime = canEnregister && !crossesCall;

    // A single definition can replace an input's live range if both values
    // use one register of the same class.
    bool checkInputs = hasPressure && candidate->IsConservative() && singleDef && varTypeIsSingleReg(expr) &&
                       expr->OperIsSimple() && (!crossesCall || (singleUse && compiler->compEnregLocals()));
    bool storedComputation = checkInputs && canShareAcrossCall;

    // ARM64 and RISC-V group constants by ignoring their low 12 bits.
    // ARM64 can cover the entire adjustment with one ADD or SUB.
    // RISC-V ADDI only accepts a signed 12-bit immediate.
    // Across calls, only amortize the capture when all uses share one
    // definition. With multiple definitions, uses on one path may pay
    // for keeping an unrelated base live across a call on another path.
    const bool canCreditSharedBase =
        TargetArchitecture::IsArm64 && candidate->IsSharedConst() && (!crossesCall || singleDef);

    // Only identical literals can use the base register without an adjustment.
    bool canReuseLiteral = false;
    if (loadStoreResult && expr->IsIntegralConst())
    {
        canReuseLiteral = priceCallFreeLifetime;
        if (canCreditSharedBase && crossesCall)
        {
            // Reserve the first use for keeping the literal live across the call.
            canReuseLiteral =
                candidate->IsModerate() && (useCost > 1) && (useWeight > defWeight) && compiler->compEnregLocals();
        }
    }

    // Only a direct assignment can share the destination local's register.
    auto isStoredToEnregisterableLocal = [compiler](GenTree* root, GenTree* tree) {
        return root->OperIs(GT_STORE_LCL_VAR) && (root->Data() == tree) &&
               compiler->lvaGetDesc(root->AsLclVar())->IsEnregisterableLcl();
    };

    auto hasBinaryOperands = [](GenTree* tree) {
        return tree->OperIsBinary() && !tree->OperIs(GT_COMMA, GT_INTRINSIC) && (tree->gtGetOp1() != nullptr) &&
               (tree->gtGetOp2IfPresent() != nullptr);
    };

    // These expressions normally produce a register result on load/store
    // targets. A compare may only set flags, and a shift or cast folded
    // into an address is excluded during candidate discovery.
    auto canMaterializeInRegister = [=](GenTree* tree) {
        return tree->OperIs(GT_IND) || GenTree::OperIsArrMetaData(tree->OperGet()) ||
               (hasBinaryOperands(tree) && !tree->OperIsCompare());
    };

    auto isMaterializedStoreValue = [=](GenTree* root, GenTree* tree) {
        // A store still needs the value when it is the right side of a comma.
        if (!root->OperIsStore() || (root->Data()->gtEffectiveVal() != tree))
        {
            return false;
        }

        // Keep this credit conservative for reference loads. A store can
        // consume a reference directly, but sharing it across a call can
        // require an extra callee-saved register and copies at both ends.
        if (!varTypeIsIntegral(tree) || !varTypeIsSingleReg(tree) || !root->TypeIs(tree->TypeGet()))
        {
            return false;
        }

        // An update such as x.f += delta can compute the same value
        // that later uses would read back from memory.
        return canMaterializeInRegister(tree);
    };

    // Morph normally puts constants on the right of commutative operations
    // and comparisons. Check only the adjacent consumer to avoid walking
    // the statement to find the parent.
    auto isRightOperand = [](GenTree* tree) {
        GenTree* user = tree->gtNext;
        return (user != nullptr) &&
               (user->OperIs(GT_ADD, GT_SUB, GT_MUL, GT_AND, GT_OR, GT_XOR) || user->OperIsCmpCompare()) &&
               (user->gtGetOp2() == tree);
    };

    // Two locals holding the same value can have different reload costs
    // because of their reference counts. Don't credit the more expensive
    // reload when the same unary operation already has a cheaper input.
    // Preserve the cost of the operation itself at this particular use.
    auto adjustLocalInputCost = [expr](GenTree* tree, unsigned* useEx, unsigned* useSz) {
        if ((tree->OperGet() != expr->OperGet()) || !tree->OperIsUnary())
        {
            return;
        }

        GenTree* input = tree->gtGetOp1();
        GenTree* other = expr->gtGetOp1();
        if ((input == nullptr) || !input->OperIs(GT_LCL_VAR) || (other == nullptr) || !other->OperIs(GT_LCL_VAR) ||
            (input->GetVN(VNK_Liberal) != other->GetVN(VNK_Liberal)))
        {
            return;
        }

        // A folded operand may already cost less than its input.
        auto adjust = [](unsigned cost, unsigned inputCost, unsigned otherCost) {
            return (cost >= inputCost) ? cost - inputCost + min(inputCost, otherCost) : cost;
        };
        *useEx = adjust(*useEx, input->GetCostEx(), other->GetCostEx());
        *useSz = adjust(*useSz, input->GetCostSz(), other->GetCostSz());
    };

    // Look for (base + offset) + displacement where assertion propagation
    // can turn the computed offset into a constant after CSE.
    auto canFoldIntoDisplacement = [compiler](GenTree* tree) {
        if (!tree->OperIs(GT_ADD) || tree->gtOverflow())
        {
            return false;
        }

        GenTree* offset = tree->gtGetOp2();
        if (!tree->gtGetOp1()->OperIs(GT_LCL_VAR) || offset->OperIsLeaf())
        {
            return false;
        }

        // Match the adjacent constant and its ADD without walking the statement.
        GenTree* displacement = tree->gtNext;
        if ((displacement == nullptr) || !displacement->IsIntCnsFitsInI32() || displacement->IsIconHandle())
        {
            return false;
        }

        GenTree* addr = displacement->gtNext;
        if ((addr == nullptr) || !addr->OperIs(GT_ADD) || !addr->IsPartOfAddressMode())
        {
            return false;
        }

        if ((addr->gtGetOp1() != tree) || (addr->gtGetOp2() != displacement))
        {
            return false;
        }

        int32_t value;
        if (!compiler->vnStore->IsVNIntegralConstant(offset->GetVN(VNK_Conservative), &value))
        {
            return false;
        }

        // Use a signed byte as a conservative estimate of a small displacement.
        const int64_t combined = static_cast<int64_t>(value) + displacement->AsIntCon()->IconValue();
        return FitsIn<int8_t>(combined);
    };

    // Keep only SSA names used by every active occurrence, in either operand position.
    GenTreeLclVar* commonInputs[2] = {};
    BasicBlock*    defBlock        = nullptr;

    auto sameInput = [](GenTreeLclVar* input, GenTreeLclVar* other) {
        return (other != nullptr) && (input->GetLclNum() == other->GetLclNum()) &&
               (input->GetSsaNum() == other->GetSsaNum());
    };

    CSECost  cost;
    weight_t materializedDefWeight = 0;
    weight_t storedDefWeight       = 0;
    weight_t hoistedDefWeight      = 0;
    unsigned hoistedSize           = 0;
    unsigned hoistedUses           = 0;
    bool     allUsesAreLoads       = true;
    bool     endsAtStore           = false;
    unsigned uses                  = 0;
    for (treeStmtLst* occurrence = &dsc->csdTreeList; occurrence != nullptr; occurrence = occurrence->tslNext)
    {
        GenTree* tree = occurrence->tslTree;
        if (static_cast<unsigned>(GET_CSE_INDEX(tree->gtCSEnum)) != candidate->CseIndex())
        {
            continue;
        }

        GenTree* root = occurrence->tslStmt->GetRootNode();
        // A computation feeding a local already needs a register at each end.
        // Count distinct variable inputs. An immediate can fold into its user,
        // and two copies of the same value only need one live input.
        if (storedComputation)
        {
            storedComputation = isStoredToEnregisterableLocal(root, tree) && hasBinaryOperands(tree) &&
                                !tree->gtGetOp1()->IsInvariant() && !tree->gtGetOp2()->IsInvariant() &&
                                (tree->gtGetOp1()->GetVN(VNK_Liberal) != tree->gtGetOp2()->GetVN(VNK_Liberal));
        }

        if (checkInputs)
        {
            GenTreeLclVar* left  = nullptr;
            GenTreeLclVar* right = nullptr;
            if (tree->OperIsSimple())
            {
                left  = GetCSEInputLocal(tree->gtGetOp1(), expr);
                right = GetCSEInputLocal(tree->gtGetOp2IfPresent(), expr);
            }

            // The first active occurrence can be a use.
            if ((uses == 0) && (defBlock == nullptr))
            {
                commonInputs[0] = left;
                commonInputs[1] = right;
            }
            else
            {
                for (GenTreeLclVar*& input : commonInputs)
                {
                    if ((input != nullptr) && !sameInput(input, left) && !sameInput(input, right))
                    {
                        input = nullptr;
                    }
                }
            }

            checkInputs = (commonInputs[0] != nullptr) || (commonInputs[1] != nullptr);
        }

        unsigned useEx = tree->GetCostEx();
        unsigned useSz = tree->GetCostSz();

        bool mayReuseLoadResult = loadStoreResult && tree->OperIs(GT_IND);

        const bool costlyLiteral  = loadStoreResult && (useEx > 1) && tree->IsIntegralConst();
        const bool hoisted        = (tree->gtFlags & GTF_MAKE_CSE) != 0;
        const bool hoistedLiteral = hoisted && costlyLiteral && !tree->IsIconHandle();

        if (canReuseLiteral)
        {
            canReuseLiteral = costlyLiteral && !tree->IsIconHandle() &&
                              (tree->GetVN(VNK_Liberal) == expr->GetVN(VNK_Liberal)) &&
                              (!crossesCall || hoistedLiteral || isRightOperand(tree));
            assert(!canReuseLiteral || (useSz >= useCost));
        }

        if (IS_CSE_DEF(tree->gtCSEnum))
        {
            assert(!checkInputs || (defBlock == nullptr));
            defBlock = occurrence->tslBlock;

            // A hoisted literal must be materialized in the preheader. Replace
            // the one-unit capture with its tree cost, retaining any pressure
            // surcharge. The resulting register can still feed identical uses.
            if (hoistedLiteral)
            {
                const weight_t weight = occurrence->tslBlock->getBBWeight(compiler);
                hoistedDefWeight += weight;
                cost.capture += weight * (useEx - 1);
                hoistedSize += useSz;
                continue;
            }

            // A register result can become the CSE temp without a copy.
            // Retain at least one unit of capture cost unless an aggressive
            // single definition can reuse the register of a load.
            if (priceCallFreeLifetime && (defCost > 1) && loadStoreResult && canMaterializeInRegister(tree))
            {
                materializedDefWeight += occurrence->tslBlock->getBBWeight(compiler);
            }
            else if (priceCallFreeLifetime && candidate->IsAggressive() && singleDef && mayReuseLoadResult)
            {
                materializedDefWeight = min(defWeight, useWeight);
            }
            // A store already needs its input. Across a call, only credit
            // a load that would have to go through a register anyway.
            else if (canEnregister && (!crossesCall || mayReuseLoadResult) && isMaterializedStoreValue(root, tree))
            {
                storedDefWeight += occurrence->tslBlock->getBBWeight(compiler);
            }
            else if ((defCost > 1) && canCreditSharedBase && costlyLiteral && !hoisted)
            {
                materializedDefWeight += occurrence->tslBlock->getBBWeight(compiler);
            }
            continue;
        }

        uses++;
        // optPerformHoistExpr inserts an unused copy in the preheader. When
        // another definition reaches it, eliminating the copy saves no work.
        if (hoistedLiteral)
        {
            hoistedUses++;
            useWeight = max(0.0, useWeight - occurrence->tslBlock->getBBWeight(compiler));
            continue;
        }

        allUsesAreLoads &= tree->OperIs(GT_IND, GT_LCL_FLD) || GenTree::OperIsArrMetaData(tree->OperGet());
        if (canEnregister && singleUse && (useCost > 1))
        {
            endsAtStore =
                isStoredToEnregisterableLocal(root, tree) && varTypeIsSingleReg(tree) && !tree->TypeIs(TYP_STRUCT);
        }

        adjustLocalInputCost(tree, &useEx, &useSz);

        // Once the offsets fold together, only the base read remains.
        if (canFoldIntoDisplacement(tree))
        {
            useEx = tree->gtGetOp1()->GetCostEx();
            useSz = tree->gtGetOp1()->GetCostSz();
        }

        cost.removed += occurrence->tslBlock->getBBWeight(compiler) * useEx;
        if (useSz > useCost)
        {
            cost.sizeSavings += useSz - useCost;
        }
    }
    assert(uses == dsc->csdUseCount);

    // The credit applies to every eligible definition. A single cold load
    // among arithmetic uses should not earn it for the whole candidate.
    if (allUsesAreLoads)
    {
        // If this would make capture free, limit the saving to the
        // frequency of the reads it can replace.
        materializedDefWeight += (defCost == 1) ? min(storedDefWeight, useWeight) : storedDefWeight;
    }

    auto canReplaceInput = [&](GenTreeLclVar* input) {
        if ((input == nullptr) || !input->HasSsaName())
        {
            return false;
        }

        LclVarDsc* var = compiler->lvaGetDesc(input);
        if (!var->lvTracked || var->lvIsStructField || var->lvImplicitlyReferenced || var->lvPinned ||
            !var->IsEnregisterableLcl())
        {
            return false;
        }

        // Reentering the CSE definition's block must also redefine the input.
        LclSsaVarDsc* ssa = var->GetPerSsaData(input->GetSsaNum());
        if ((ssa->GetDefNode() == nullptr) || (ssa->GetBlock() != defBlock))
        {
            return false;
        }

        // The definition and each use consume the input once. SSA counts can
        // be stale after earlier optimizations, so this is a cost estimate only.
        return !ssa->HasPhiUse() && (ssa->GetNumUses() != USHRT_MAX) && (ssa->GetNumUses() == 1 + uses);
    };

    const bool replacesInput = checkInputs && (canReplaceInput(commonInputs[0]) || canReplaceInput(commonInputs[1]));

    // The temp may replace an existing live range or feed the sole
    // destination directly. Otherwise account for the cost above one read.
    cost.reads = useWeight;
    if (!replacesInput && (!endsAtStore || crossesCall))
    {
        // Moderate promotion expects a register between calls. Charge a
        // reload only at uses which may have crossed a call. Earlier CSEs
        // may have removed uses, so cap the estimate at the remaining weight.
        //
        // A shared constant base can still require an adjustment at a
        // call-free use. Its cost is amortized separately below.
        if (hasPressure && candidate->IsModerate() && crossesCall && !candidate->IsSharedConst())
        {
            const weight_t crossed = min(useWeight, dsc->csdCallUseWtCnt);
            cost.reloads           = crossed * (useCost - 1);
            if (allUsesAreLoads)
            {
                // A stack temp can turn even a call-free use back into a load.
                cost.maxSpillCost = (useWeight - crossed) * (useCost - 1);
            }
        }
        else
        {
            // A conservative temp may need a stack home on every path.
            cost.pressure = useWeight * (useCost - 1);
        }
    }

    // Replacing a load that feeds a local store lets the destination
    // take over the preserved value. Keep the pressure charge for the
    // lifetime across the call even when the copies disappear.
    const bool replacesLoad = canShareAcrossCall && allUsesAreLoads && endsAtStore;
    if ((replacesLoad || storedComputation) && !replacesInput)
    {
        if (hasPressure && replacesLoad && !storedComputation)
        {
            // A spilled result still needs a store and a reload to reach the destination.
            cost.maxSpillCost += (defWeight - materializedDefWeight) + cost.reads;
        }
        materializedDefWeight = defWeight;
        cost.reads            = 0;
    }
    else if (canReuseLiteral && !crossesCall)
    {
        // Reuse the register at every real use. Only definitions already
        // present before hoisting can also save the capture.
        materializedDefWeight = defWeight - hoistedDefWeight;
        cost.reads            = 0;
        cost.sizeSavings += uses - hoistedUses;
    }
    else if (canCreditSharedBase)
    {
        // Only repeated uses can save more than the adjustment costs.
        const weight_t repeated = max(0.0, useWeight - defWeight);
        materializedDefWeight   = min(materializedDefWeight, repeated);

        // An identical literal needs no adjustment on subsequent reads.
        if (canReuseLiteral)
        {
            cost.reads -= repeated;
        }
    }
    if (allUsesAreLoads)
    {
        // A spill can undo the credit for sharing a load. Phase out the
        // credit over one exposed use per definition or invocation.
        cost.spillWeight = min(defWeight, BB_UNITY_WEIGHT);
    }
    else if ((cost.reloads > 0) && (preserved != 0))
    {
        // Spilling a computation can introduce a new memory access.
        // Charge one register's share, at most once per definition.
        cost.spillWeight  = min(defWeight, cost.reloads);
        cost.maxSpillCost = cost.spillWeight / preserved;
    }

    cost.capture += defWeight * defCost - materializedDefWeight;
    cost.sizeSavings -= min(cost.sizeSavings, hoistedSize);
    return cost;
}

//------------------------------------------------------------------------
// GetSpillFraction: Estimate competition for callee-saved registers.
//
// Arguments:
//    candidate - CSE with uses that may cross a call
//    preserved - available callee-saved registers of the relevant class
//    threshold - exposed use weight at which to charge the full cost
//
// Returns:
//    The fraction of the maximum spill cost to charge, between zero and one.
//
weight_t CSE_Heuristic::GetSpillFraction(CSE_Candidate* candidate, unsigned preserved, weight_t threshold)
{
    const var_types type      = candidate->Expr()->TypeGet();
    weight_t        exposed   = 0;
    const unsigned  index     = candidate->CseIndex();
    const unsigned  available = Compiler::getCSEAvailBit(index);
    const unsigned  callFree  = Compiler::getCSEAvailCrossCallBit(index);
    for (treeStmtLst* occurrence = &candidate->CseDsc()->csdTreeList; occurrence != nullptr;
         occurrence              = occurrence->tslNext)
    {
        // Only active uses carry the positive candidate index.
        if (occurrence->tslTree->gtCSEnum != static_cast<int>(index))
        {
            continue;
        }

        // At entry the expression must be available, but a call on an
        // incoming path must have killed call-free availability.
        BasicBlock* block = occurrence->tslBlock;
        if (!BitVecOps::IsMember(m_compiler->cseLivenessTraits, block->bbCseIn, available) ||
            BitVecOps::IsMember(m_compiler->cseLivenessTraits, block->bbCseIn, callFree) ||
            VarSetOps::MayBeUninit(block->bbLiveIn))
        {
            continue;
        }

        // SSA liveness is approximate here. Stop as soon as the live-in
        // locals could occupy all preserved registers of this class.
        unsigned        live     = 0;
        unsigned        varIndex = 0;
        VarSetOps::Iter iter(m_compiler, block->bbLiveIn);
        while ((live < preserved) && iter.NextElem(&varIndex))
        {
            LclVarDsc* local = m_compiler->lvaGetDescByTrackedIndex(varIndex);
            if (!local->lvDoNotEnregister && varTypeUsesSameRegType(local->TypeGet(), type))
            {
                live += varTypeIsMultiReg(local->TypeGet()) ? 2 : 1;
            }
        }

        if (live >= preserved)
        {
            exposed += block->getBBWeight(m_compiler);
            if ((exposed > 0) && (exposed >= threshold))
            {
                return 1;
            }
        }
    }

    return (exposed > 0) ? (exposed / threshold) : 0;
}

//------------------------------------------------------------------------
// PromotionCheck: decide whether to perform this CSE
//
// Arguments:
//   candidate - cse candidate to consider
//
// Return Value:
//   true if the CSE should be performed
//
bool CSE_Heuristic::PromotionCheck(CSE_Candidate* candidate)
{
    bool result = false;

#ifdef DEBUG
    if (m_compiler->optConfigDisableCSE2())
    {
        return false; // skip this CSE
    }
#endif

    // At a definition we still evaluate the expression, then save the result in
    // a temporary and immediately read it back. At each subsequent use we replace
    // the expression with a read of the temporary. The cost of evaluating the
    // expression at original definitions cancels out. A definition inserted
    // by loop hoisting may introduce work, accounted for in EstimateCSECost.
    //
    //   Without CSE = sum(cost of each expression replaced at a use)
    //   With CSE    = defCount * cse_def_cost + useCount * cse_use_cost
    //
    // The sum matters because trees with the same value number can have different
    // costs. For example, an earlier CSE may have simplified just one of the uses.
    // Weight each occurrence by block frequency when estimating execution cost.
    //
    // To estimate the temporary's costs before register allocation, compare its
    // reference count with the cutoffs derived from the tracked locals. For
    // execution cost, aggressive promotion assumes the temporary stays in a
    // register. Moderate promotion charges more to capture the result and allows
    // for a reload across a call. Conservative promotion also charges for the
    // pressure of keeping another value live between the definition and its uses.
    //
    // EstimateCSECost prices reads, reloads and pressure. A temporary
    // that replaces a dying input need not add pressure.
    // We favor CSE when the work removed plus the credit for code size savings
    // covers capture, reads, register pressure and call preservation costs.
    unsigned cse_def_cost;
    unsigned cse_use_cost;

    unsigned extra_yes_cost = 0;

    // Only temps spanning calls compete for callee-saved registers.
    const weight_t cseRefCnt        = candidate->RefCount();
    const weight_t aggressiveCutoff = candidate->LiveAcrossCall() ? aggressiveRefCnt : initialAggressiveRefCnt;
    const weight_t moderateCutoff   = candidate->LiveAcrossCall() ? moderateRefCnt : initialModerateRefCnt;

    // A new temp competes with the current tracked locals. If the budget
    // is full, allow for a stack home even for an enregisterable type.
    const bool canTrack = m_compiler->lvaTrackedCount < (unsigned)JitConfig.JitMaxLocalsToTrack();

    const var_types type                 = candidate->Expr()->TypeGet();
    const bool      canEnregister        = type != TYP_STRUCT;
    unsigned        slotCount            = 1;
    unsigned        preserved            = 0;
    bool            belowAggressiveLimit = false;
    bool            needsSpillAcrossCall = false;
    if (canEnregister)
    {
        const RegisterBudget regs = GetRegisterBudget(type);
        preserved                 = regs.preserved;
        belowAggressiveLimit      = regs.demand < regs.AggressiveLimit();
        needsSpillAcrossCall      = preserved == 0;
#if FEATURE_PARTIAL_SIMD_CALLEE_SAVE
        needsSpillAcrossCall |= Compiler::varTypeNeedsPartialCalleeSave(type);
#endif
    }
    else
    {
        // Estimate the cost of copying a struct in pointer-sized slots.
        unsigned size = candidate->Expr()->GetLayout(m_compiler)->GetSize();
        slotCount     = (size + TARGET_POINTER_SIZE - 1) / TARGET_POINTER_SIZE;
    }

    // WasmRegAlloc gives each eligible temp its own virtual register, even for i64.
    // It survives calls without competing for registers.
    bool hasRegisterPressure = true;
    if (TargetArchitecture::IsWasm && canEnregister && canTrack && m_compiler->compEnregLocals())
    {
        // Locals live across handler boundaries need a stack home. GC references
        // live at safepoints also need shadow-stack stores. Before lowering,
        // approximate these with a multi-block lifetime in an EH method and
        // call liveness, respectively.
        CSEdsc*    dsc = candidate->CseDsc();
        const bool mayCrossHandler =
            (m_compiler->compHndBBtabCount != 0) && (dsc->csdTreeList.tslBlock != dsc->csdTreeLast->tslBlock);
        const bool gcLiveAcrossCall = varTypeIsGC(candidate->Expr()) && candidate->LiveAcrossCall();
        hasRegisterPressure         = mayCrossHandler || gcLiveAcrossCall;
    }

    // Use the minimum costs when we expect the temp to stay in a register.
    // On Wasm, local.tee captures the definition and local.get reads each use.
    if (canEnregister && (!hasRegisterPressure || (cseRefCnt >= aggressiveCutoff)))
    {
        candidate->SetAggressive();
        if (hasRegisterPressure)
        {
            JITDUMP("Aggressive CSE Promotion (%f >= %f)\n", cseRefCnt, aggressiveCutoff);
        }
        else
        {
            JITDUMP("Aggressive CSE Promotion (virtual register)\n");
        }
        cse_def_cost = 1;
        cse_use_cost = 1;
    }
    else if (cseRefCnt >= moderateCutoff)
    {
        candidate->SetModerate();
        JITDUMP("Moderate CSE Promotion (%f >= %f)\n", cseRefCnt, moderateCutoff);

        // Expect a register between calls. If the callee-saved registers
        // are busy we may also need to reload the value after a call.
        cse_def_cost = 2;
        cse_use_cost = canEnregister ? 1 : 3;
        if (canEnregister && candidate->LiveAcrossCall() && !belowAggressiveLimit)
        {
            cse_use_cost++;
        }
    }
    else
    {
        candidate->SetConservative();
        JITDUMP("Conservative CSE Promotion (%f < %f)\n", cseRefCnt, moderateCutoff);

        // Allow for a stack home throughout the lifetime.
        cse_def_cost = 2;
        cse_use_cost = (canEnregister && !candidate->LiveAcrossCall()) ? 2 : 3;
        if (!canTrack)
        {
            cse_def_cost++;
            cse_use_cost++;
        }
    }

    if (slotCount > 1)
    {
        cse_def_cost *= slotCount;
        cse_use_cost *= slotCount;
    }

    // A physical register may need to be saved across a call.
    if (hasRegisterPressure && candidate->LiveAcrossCall())
    {
        // Conservative costs already allow for spills. Otherwise charge for
        // saving and restoring a value that no register can preserve in full.
        if (needsSpillAcrossCall && !candidate->IsConservative())
        {
            cse_def_cost++;
            cse_use_cost++;
        }

        if (belowAggressiveLimit)
        {
            // Extra cost in case we have to spill/restore a caller saved register
            extra_yes_cost = BB_UNITY_WEIGHT_UNSIGNED;

            if (cseRefCnt < moderateCutoff) // If Conservative CSE promotion
            {
                extra_yes_cost *= 2; // full cost if we are being Conservative
            }
        }
    }

    CSECost cost = EstimateCSECost(m_compiler, candidate, canEnregister, cse_def_cost, cse_use_cost,
                                   needsSpillAcrossCall ? 0u : preserved);

    constexpr unsigned sizeWeight    = 2;
    const unsigned     extra_no_cost = cost.sizeSavings * sizeWeight;
    const weight_t     no_cse_cost   = cost.removed + extra_no_cost;
    weight_t           yes_cse_cost  = cost.WithCSE() + extra_yes_cost;

    auto profitableAt = [no_cse_cost](weight_t price) {
        return (price <= no_cse_cost) || Compiler::fgProfileWeightsNearlyEqual(price, no_cse_cost);
    };

    // Only inspect live sets if spilling could change the decision.
    if ((cost.maxSpillCost > 0) && profitableAt(yes_cse_cost) && !profitableAt(yes_cse_cost + cost.maxSpillCost))
    {
        cost.pressure += cost.maxSpillCost * GetSpillFraction(candidate, preserved, cost.spillWeight);
        yes_cse_cost = cost.WithCSE() + extra_yes_cost;
    }

    const bool profitable = profitableAt(yes_cse_cost);

#ifdef DEBUG
    if (m_compiler->verbose)
    {
        printf("cseRefCnt=%f, aggressiveRefCnt=%f, moderateRefCnt=%f\n", cseRefCnt, aggressiveCutoff, moderateCutoff);
        printf("defCnt=%f, useCnt=%f, cost=%d, size=%d%s\n", candidate->DefCount(), candidate->UseCount(),
               candidate->Cost(), candidate->Size(), candidate->LiveAcrossCall() ? ", LiveAcrossCall" : "");
        printf("def_cost=%d, use_cost=%d, extra_no_cost=%d, extra_yes_cost=%d\n", cse_def_cost, cse_use_cost,
               extra_no_cost, extra_yes_cost);

        printf("CSE work removed=%f, capture=%f, reads=%f, live range cost=%f, reloads=%f\n", cost.removed,
               cost.capture, cost.reads, cost.pressure, cost.reloads);
        printf("CSE cost savings check (%f >= %f) %s\n", no_cse_cost, yes_cse_cost, profitable ? "passes" : "fails");
    }
#endif // DEBUG

    // Promote candidates that pass the profitability check. Under stress,
    // also consider rejected candidates, favoring those closest to breaking even.
    if (profitable)
    {
        result = true; // Yes make this a CSE
    }
    else
    {
        /* In stress mode we will make some extra CSEs */
        if (no_cse_cost > 0)
        {
            int percentage = (int)((no_cse_cost * 100) / yes_cse_cost);

            if (m_compiler->compStressCompile(Compiler::STRESS_MAKE_CSE, percentage))
            {
                result = true; // Yes make this a CSE
            }
        }
    }

    return result;
}

// IsCompatibleType() takes two var_types and returns true if they
// are compatible types for CSE substitution
//
bool CSE_HeuristicCommon::IsCompatibleType(var_types cseLclVarTyp, var_types expTyp)
{
    // Exact type match is the expected case
    if (cseLclVarTyp == expTyp)
    {
        return true;
    }

    // We also allow TYP_BYREF and TYP_I_IMPL as compatible types
    //
    if ((cseLclVarTyp == TYP_BYREF) && (expTyp == TYP_I_IMPL))
    {
        return true;
    }
    if ((cseLclVarTyp == TYP_I_IMPL) && (expTyp == TYP_BYREF))
    {
        return true;
    }

    // Otherwise we have incompatible types
    return false;
}

//------------------------------------------------------------------------
// PerformCSE: takes a successful candidate and performs the appropriate replacements
//
// Arguments:
//    successfulCandidate - cse candidate to perform
//
// It will replace all of the CSE defs with writes to a new "cse0" LclVar
// and will replace all of the CSE uses with reads of the "cse0" LclVar
//
// It will also put cse0 into SSA if there is just one def.
//
void CSE_HeuristicCommon::PerformCSE(CSE_Candidate* successfulCandidate)
{
    AdjustHeuristic(successfulCandidate);
    CSEdsc* const dsc = successfulCandidate->CseDsc();

#ifdef DEBUG
    // Setup the message arg for lvaGrabTemp()
    //
    const char* heuristicTempMessage = "";

    if (successfulCandidate->IsAggressive())
    {
        heuristicTempMessage = ": aggressive";
    }
    else if (successfulCandidate->IsModerate())
    {
        heuristicTempMessage = ": moderate";
    }
    else if (successfulCandidate->IsConservative())
    {
        heuristicTempMessage = ": conservative";
    }
    else if (successfulCandidate->IsStressCSE())
    {
        heuristicTempMessage = ": stress";
    }
    else if (successfulCandidate->IsRandom())
    {
        heuristicTempMessage = ": random";
    }

    const char* const grabTempMessage = m_compiler->printfAlloc(FMT_CSE "%s", dsc->csdIndex, heuristicTempMessage);

    // Add this candidate to the CSE sequence
    //
    m_sequence->push_back(dsc->csdIndex);

#endif // DEBUG

    //  Allocate a CSE temp
    //
    unsigned  cseLclVarNum = m_compiler->lvaGrabTemp(false DEBUGARG(grabTempMessage));
    var_types cseLclVarTyp = genActualType(successfulCandidate->Expr()->TypeGet());

    LclVarDsc* const lclDsc = m_compiler->lvaGetDesc(cseLclVarNum);
    if (cseLclVarTyp == TYP_STRUCT)
    {
        m_compiler->lvaSetStruct(cseLclVarNum, successfulCandidate->Expr()->GetLayout(m_compiler), false);
    }
    lclDsc->lvType  = cseLclVarTyp;
    lclDsc->lvIsCSE = true;

    // Record that we created a new LclVar for use as a CSE temp
    //
    m_addCSEcount++;
    m_compiler->optCSEcount++;
    m_compiler->Metrics.CseCount++;

    //  Walk all references to this CSE, adding an store to
    //  the CSE temp to all defs and changing all refs to
    //  a simple use of the CSE temp.
    //
    //  Later we will unmark any nested CSE's for the CSE uses.
    //

    INDEBUG(lclDsc->lvIsMultiDefCSE = dsc->csdDefCount > 1);

    // Verify that all of the ValueNumbers in this list are correct as
    // Morph will change them when it performs a mutating operation.
    //
    bool         setRefCnt      = true;
    bool         allSame        = true;
    bool         isSharedConst  = successfulCandidate->IsSharedConst();
    ValueNum     bestVN         = ValueNumStore::NoVN;
    bool         bestIsDef      = false;
    ssize_t      bestConstValue = 0;
    treeStmtLst* lst            = &dsc->csdTreeList;

    while (lst != nullptr)
    {
        // Ignore this node if the gtCSEnum value has been cleared
        if (IS_CSE_INDEX(lst->tslTree->gtCSEnum))
        {
            // We used the liberal Value numbers when building the set of CSE
            ValueNum currVN = m_compiler->vnStore->VNLiberalNormalValue(lst->tslTree->gtVNPair);
            assert(currVN != ValueNumStore::NoVN);
            ssize_t curConstValue = isSharedConst ? m_compiler->vnStore->CoercedConstantValue<ssize_t>(currVN) : 0;

            GenTree* exp   = lst->tslTree;
            bool     isDef = IS_CSE_DEF(exp->gtCSEnum);

            if (bestVN == ValueNumStore::NoVN)
            {
                // first entry
                // set bestVN
                bestVN = currVN;

                if (isSharedConst)
                {
                    // set bestConstValue and bestIsDef
                    bestConstValue = curConstValue;
                    bestIsDef      = isDef;
                }
            }
            else if (currVN != bestVN)
            {
                assert(isSharedConst); // Must be true when we have differing VNs

                // subsequent entry
                // clear allSame and check for a lower constant
                allSame = false;

                ssize_t diff = curConstValue - bestConstValue;

                // The ARM addressing modes allow for a subtraction of up to 255
                // so we will allow the diff to be up to -255 before replacing a CSE def
                // This will minimize the number of extra subtract instructions.
                //
                if ((bestIsDef && (diff < -255)) || (!bestIsDef && (diff < 0)))
                {
                    // set new bestVN, bestConstValue and bestIsDef
                    bestVN         = currVN;
                    bestConstValue = curConstValue;
                    bestIsDef      = isDef;
                }
            }

            BasicBlock* blk       = lst->tslBlock;
            weight_t    curWeight = blk->getBBWeight(m_compiler);

            if (setRefCnt)
            {
                lclDsc->setLvRefCnt(1);
                lclDsc->setLvRefCntWtd(curWeight);
                setRefCnt = false;
            }
            else
            {
                lclDsc->incRefCnts(curWeight, m_compiler);
            }

            // A CSE Def references the LclVar twice
            //
            if (isDef)
            {
                lclDsc->incRefCnts(curWeight, m_compiler);
                INDEBUG(lclDsc->lvIsHoist |= ((lst->tslTree->gtFlags & GTF_MAKE_CSE) != 0));
            }
        }
        lst = lst->tslNext;
    }

    dsc->csdConstDefValue = bestConstValue;
    dsc->csdConstDefVN    = bestVN;

#ifdef DEBUG
    if (m_compiler->verbose)
    {
        if (!allSame)
        {
            if (isSharedConst)
            {
                printf("\nWe have shared Const CSE's and selected " FMT_VN " with a value of 0x%zx as the base.\n",
                       dsc->csdConstDefVN, (size_t)dspPtr(dsc->csdConstDefValue));
            }
            else // !isSharedConst
            {
                lst                = &dsc->csdTreeList;
                GenTree* firstTree = lst->tslTree;
                printf("In %s, CSE (oper = %s, type = %s) has differing VNs: ", m_compiler->info.compFullName,
                       GenTree::OpName(firstTree->OperGet()), varTypeName(firstTree->TypeGet()));
                while (lst != nullptr)
                {
                    if (IS_CSE_INDEX(lst->tslTree->gtCSEnum))
                    {
                        ValueNum currVN = m_compiler->vnStore->VNLiberalNormalValue(lst->tslTree->gtVNPair);
                        printf("[%06d](%s " FMT_VN ") ", m_compiler->dspTreeID(lst->tslTree),
                               IS_CSE_USE(lst->tslTree->gtCSEnum) ? "use" : "def", currVN);
                    }
                    lst = lst->tslNext;
                }
                printf("\n");
            }
        }
    }
#endif // DEBUG

    IncrementalSsaBuilder ssaBuilder(m_compiler, cseLclVarNum);

    ArrayStack<UseDefLocation> defUses(m_compiler->getAllocator(CMK_CSE));

    // First process the defs.
    for (lst = &dsc->csdTreeList; lst != nullptr; lst = lst->tslNext)
    {
        GenTree* const    exp  = lst->tslTree;
        Statement* const  stmt = lst->tslStmt;
        BasicBlock* const blk  = lst->tslBlock;

        if (!IS_CSE_DEF(exp->gtCSEnum))
        {
            continue;
        }

#ifdef DEBUG
        if (m_compiler->verbose)
        {
            printf("\n" FMT_CSE " def at ", GET_CSE_INDEX(exp->gtCSEnum));
            Compiler::printTreeID(exp);
            printf(" replaced in " FMT_BB " with def of V%02u\n", blk->bbNum, cseLclVarNum);
        }
#endif // DEBUG

        GenTree* val = exp;
        if (isSharedConst)
        {
            ValueNum currVN   = m_compiler->vnStore->VNLiberalNormalValue(exp->gtVNPair);
            ssize_t  curValue = m_compiler->vnStore->CoercedConstantValue<ssize_t>(currVN);
            ssize_t  delta    = curValue - dsc->csdConstDefValue;
            if (delta != 0)
            {
                val = m_compiler->gtNewIconNode(dsc->csdConstDefValue, cseLclVarTyp);
                val->gtVNPair.SetBoth(dsc->csdConstDefVN);
            }
        }

        // Create a store of the value to the temp
        GenTree* store     = m_compiler->gtNewTempStore(cseLclVarNum, val);
        GenTree* origStore = store;

        if (!store->OperIs(GT_STORE_LCL_VAR))
        {
            // This can only be the case for a struct in which the 'val' was a COMMA, so
            // the store is sunk below it.
            store = store->gtEffectiveVal();
            noway_assert(origStore->OperIs(GT_COMMA) && (origStore == val));
        }
        else
        {
            noway_assert(store->Data() == val);
        }

        // Assign the proper Value Numbers.
        ValueNumPair valExc = m_compiler->vnStore->VNPExceptionSet(val->gtVNPair);
        store->gtVNPair     = m_compiler->vnStore->VNPWithExc(ValueNumStore::VNPForVoid(), valExc);
        noway_assert(store->OperIs(GT_STORE_LCL_VAR));

        // Move the information about the CSE def to the store; it now indicates a completed
        // CSE def instead of just a candidate. optCSE_canSwap uses this information to reason
        // about evaluation order in between substitutions of CSE defs/uses, and we use it
        // below to insert the locals into SSA.
        store->gtCSEnum = exp->gtCSEnum;
        exp->gtCSEnum   = NO_CSE;

        // Create a reference to the CSE temp
        GenTreeLclVar* cseLclVar = m_compiler->gtNewLclvNode(cseLclVarNum, cseLclVarTyp);
        cseLclVar->gtVNPair      = m_compiler->vnStore->VNPNormalPair(val->gtVNPair);

        GenTree* cseUse = cseLclVar;
        if (isSharedConst)
        {
            ValueNum currVN   = m_compiler->vnStore->VNLiberalNormalValue(exp->gtVNPair);
            ssize_t  curValue = m_compiler->vnStore->CoercedConstantValue<ssize_t>(currVN);
            ssize_t  delta    = curValue - dsc->csdConstDefValue;
            if (delta != 0)
            {
                GenTree* deltaNode = m_compiler->gtNewIconNode(delta, cseLclVarTyp);
                cseUse             = m_compiler->gtNewOperNode(GT_ADD, cseLclVarTyp, cseLclVar, deltaNode);
                cseUse->SetDoNotCSE();
                cseUse->gtVNPair.SetBoth(currVN);
            }
        }

        // Create a comma node for the CSE assignment
        GenTree* cse = m_compiler->gtNewOperNode(GT_COMMA, genActualType(exp), origStore, cseUse);

        // Compute new VN for the store. It usually matches 'val', but it may
        // not for shared-constant CSE.
        ValueNumPair sideEffExcSet = m_compiler->vnStore->VNPExceptionSet(origStore->gtVNPair);
        cse->gtVNPair              = m_compiler->vnStore->VNPWithExc(cseUse->gtVNPair, sideEffExcSet);

        ReplaceCSENode(stmt, exp, cse);

        ssaBuilder.InsertDef(UseDefLocation(blk, stmt, store->AsLclVar()));

        // Record the new use we created as part of this def.
        defUses.Emplace(blk, stmt, cseLclVar);
    }

    // VNs are not available in later phases, so record if every def is never negative.
    if (varTypeIsIntegral(cseLclVarTyp) && !defUses.Empty())
    {
        bool allDefsNeverNegative = true;
        for (const UseDefLocation& defUse : defUses.BottomUpOrder())
        {
            if (!m_compiler->vnStore->IsVNNeverNegative(defUse.Tree->gtVNPair.GetConservative()))
            {
                allDefsNeverNegative = false;
                break;
            }
        }
        lclDsc->SetIsNeverNegative(allDefsNeverNegative);
    }

    bool insertIntoSsa = ssaBuilder.FinalizeDefs();

    // Start out by inserting all the uses we created as part of defs into SSA.
    if (insertIntoSsa)
    {
        JITDUMP("Inserting each use created for defs into SSA\n");
        for (UseDefLocation& defUse : defUses.BottomUpOrder())
        {
            InsertUseIntoSsa(ssaBuilder, defUse);
        }
    }

    // Now process the actual uses.
    for (lst = &dsc->csdTreeList; lst != nullptr; lst = lst->tslNext)
    {
        GenTree* const    exp  = lst->tslTree;
        Statement* const  stmt = lst->tslStmt;
        BasicBlock* const blk  = lst->tslBlock;

        if (!IS_CSE_USE(exp->gtCSEnum))
        {
            continue;
        }

        // Make sure we update the weighted ref count correctly
        m_compiler->optCSEweight = blk->getBBWeight(m_compiler);

        // This is a use of the CSE
#ifdef DEBUG
        if (m_compiler->verbose)
        {
            printf("\nWorking on the replacement of the " FMT_CSE " use at ", exp->gtCSEnum);
            Compiler::printTreeID(exp);
            printf(" in " FMT_BB "\n", blk->bbNum);
        }
#endif // DEBUG

        // We will replace the CSE ref with a new tree
        // this is typically just a simple use of the new CSE LclVar
        //

        // Create a reference to the CSE temp
        GenTreeLclVar* cseLclVar = m_compiler->gtNewLclvNode(cseLclVarNum, cseLclVarTyp);
        GenTree*       cse       = cseLclVar;

        if (isSharedConst)
        {
            cseLclVar->gtVNPair.SetBoth(dsc->csdConstDefVN);

            ValueNum currVN   = m_compiler->vnStore->VNLiberalNormalValue(exp->gtVNPair);
            ssize_t  curValue = m_compiler->vnStore->CoercedConstantValue<ssize_t>(currVN);
            ssize_t  delta    = curValue - dsc->csdConstDefValue;
            if (delta != 0)
            {
                GenTree* deltaNode = m_compiler->gtNewIconNode(delta, cseLclVarTyp);
                cse                = m_compiler->gtNewOperNode(GT_ADD, cseLclVarTyp, cse, deltaNode);
                cse->SetDoNotCSE();
                cse->gtVNPair.SetBoth(currVN);
            }
        }
        else
        {
            // Use the VNP that was on the expression. The conservative VN
            // might not match the reaching def, but if things are in SSA we
            // will fix that up later.
            cse->gtVNPair = m_compiler->vnStore->VNPNormalPair(exp->gtVNPair);
        }

        // Now we need to unmark any nested CSE's uses that are found in 'exp'
        // As well we extract any nested CSE defs that are found in 'exp' and
        // these are appended to the sideEffList

        // Afterwards the set of nodes in the 'sideEffectList' are preserved and
        // all other nodes are removed.
        //
        exp->gtCSEnum = NO_CSE; // clear the gtCSEnum field

        GenTree* sideEffList = m_compiler->optExtractSideEffectsForCSE(exp);

        // If we have any side effects or extracted CSE defs then we need to create a GT_COMMA tree instead
        //
        if (sideEffList != nullptr)
        {
#ifdef DEBUG
            if (m_compiler->verbose)
            {
                printf("\nThis CSE use has side effects and/or nested CSE defs. The sideEffectList:\n");
                m_compiler->gtDispTree(sideEffList);
                printf("\n");
            }
#endif
            ValueNumPair sideEffExcSet        = m_compiler->vnStore->VNPExceptionSet(sideEffList->gtVNPair);
            ValueNumPair cseWithSideEffVNPair = m_compiler->vnStore->VNPWithExc(cse->gtVNPair, sideEffExcSet);

            // Create a comma node with the sideEffList as op1
            cse           = m_compiler->gtNewOperNode(GT_COMMA, genActualType(exp), sideEffList, cse);
            cse->gtVNPair = cseWithSideEffVNPair;
        }

        ReplaceCSENode(stmt, exp, cse);

        if (insertIntoSsa)
        {
            ValueNumPair oldLclVNP = cseLclVar->gtVNPair;
            InsertUseIntoSsa(ssaBuilder, UseDefLocation(blk, stmt, cseLclVar));

            // Update conservative VN of comma node in case we changed
            // conservative VNs due to a new reaching def
            if ((sideEffList != nullptr) && (cseLclVar->gtVNPair != oldLclVNP))
            {
                // For shared const CSE we should never change VN when finding a new reaching def.
                assert(!isSharedConst && (cse->gtEffectiveVal() == cseLclVar));
                ValueNumPair sideEffExcSet = m_compiler->vnStore->VNPExceptionSet(sideEffList->gtVNPair);
                cse->gtVNPair              = m_compiler->vnStore->VNPWithExc(cseLclVar->gtVNPair, sideEffExcSet);
            }
        }
    }
}

//------------------------------------------------------------------------
// ReplaceCSENode:
//   Replace a particular node with a new node by finding its parent and
//   updating the link.
//
// Parameters:
//   stmt    - Statement that contains the node
//   exp     - Tree to replace
//   newNode - New node to replace with
//
void CSE_HeuristicCommon::ReplaceCSENode(Statement* stmt, GenTree* exp, GenTree* newNode)
{
    newNode->CopyReg(exp); // The cse inheirits any reg num property from the original exp node
    exp->ClearRegNum();    // The exp node (for a CSE def) no longer has a register requirement

    // Walk the statement 'stmt' and find the pointer
    // in the tree is pointing to 'exp'
    //
    Compiler::FindLinkData linkData = m_compiler->gtFindLink(stmt, exp);
    GenTree**              link     = linkData.result;

#ifdef DEBUG
    if (link == nullptr)
    {
        printf("\ngtFindLink failed: stm=");
        Compiler::printStmtID(stmt);
        printf(", exp=");
        Compiler::printTreeID(exp);
        printf("\n");
        printf("stm =");
        m_compiler->gtDispStmt(stmt);
        printf("\n");
        printf("exp =");
        m_compiler->gtDispTree(exp);
        printf("\n");
    }
#endif // DEBUG

    noway_assert(link);

    // Mutate this link, thus replacing the old exp with the new CSE representation
    //
    *link = newNode;

    m_compiler->gtSetStmtInfo(stmt);
    m_compiler->fgSetStmtSeq(stmt);
    m_compiler->gtUpdateStmtSideEffects(stmt);
}

//------------------------------------------------------------------------
// InsertUseIntoSsa:
//   Insert a use into SSA form, updating its conservative VN to match its
//   reaching definition in the process.
//
// Parameters:
//   ssaBuilder - Incremental SSA builder that has already had definitions inserted
//   useDefLoc  - Location of the new use
//
void CSE_HeuristicCommon::InsertUseIntoSsa(IncrementalSsaBuilder& ssaBuilder, const UseDefLocation& useDefLoc)
{
    ssaBuilder.InsertUse(useDefLoc);

    GenTreeLclVar* lcl = useDefLoc.Tree;
    assert(lcl->HasSsaName());

    LclVarDsc* lclDsc = m_compiler->lvaGetDesc(lcl);
    // Fix up the conservative VN using information about the reaching def.
    LclSsaVarDsc* ssaDsc = lclDsc->GetPerSsaData(lcl->GetSsaNum());

    ValueNum oldConservativeVN = lcl->gtVNPair.GetConservative();
    lcl->gtVNPair              = ssaDsc->m_vnPair;

    // If the old VN was flagged as a checked bound then propagate that to the
    // new VN to make sure assertion prop will pay attention to this VN.
    if ((oldConservativeVN != ssaDsc->m_vnPair.GetConservative()) &&
        m_compiler->vnStore->IsVNCheckedBound(oldConservativeVN) &&
        !m_compiler->vnStore->IsVNConstant(ssaDsc->m_vnPair.GetConservative()))
    {
        m_compiler->vnStore->SetVNIsCheckedBound(ssaDsc->m_vnPair.GetConservative());
    }
}

void CSE_Heuristic::AdjustHeuristic(CSE_Candidate* successfulCandidate)
{
    if (successfulCandidate->LiveAcrossCall())
    {
        const weight_t cseRefCnt = successfulCandidate->RefCount();

        if (cseRefCnt > aggressiveRefCnt)
        {
            aggressiveRefCnt += BB_UNITY_WEIGHT;
        }

        if (cseRefCnt > moderateRefCnt)
        {
            moderateRefCnt += BB_UNITY_WEIGHT / 2;
        }
    }
}

//------------------------------------------------------------------------
// ConsiderCandidates: examine candidates and perform CSEs.
//
// Notes:
//   Consider each of the CSE candidates and if the CSE passes
//   the PromotionCheck then transform the CSE by calling PerformCSE
//
void CSE_HeuristicCommon::ConsiderCandidates()
{
    /* Consider each CSE candidate, in order of decreasing cost */
    unsigned cnt = m_compiler->optCSECandidateCount;
    CSEdsc** ptr = sortTab;
    for (; (cnt > 0); cnt--, ptr++)
    {
        const int     attempt = m_compiler->optCSEattempt++;
        CSEdsc* const dsc     = *ptr;
        CSE_Candidate candidate(dsc);

        if (!dsc->IsViable())
        {
            continue;
        }

        candidate.InitializeCounts();

#ifdef DEBUG
        if (m_compiler->verbose)
        {
            if (!Compiler::Is_Shared_Const_CSE(dsc->csdHashKey))
            {
                printf("\nConsidering " FMT_CSE " {$%-3zx, $%-3x} [def=%3f, use=%3f, cost=%3u%s]\n",
                       candidate.CseIndex(), dsc->csdHashKey, dsc->defExcSetPromise, candidate.DefCount(),
                       candidate.UseCount(), candidate.Cost(), dsc->csdLiveAcrossCall ? ", call" : "      ");
            }
            else
            {
                size_t kVal = Compiler::Decode_Shared_Const_CSE_Value(dsc->csdHashKey);
                printf("\nConsidering " FMT_CSE " {K_%zx} [def=%3f, use=%3f, cost=%3u%s]\n", candidate.CseIndex(),
                       (size_t)dspPtr(kVal), candidate.DefCount(), candidate.UseCount(), candidate.Cost(),
                       dsc->csdLiveAcrossCall ? ", call" : "      ");
            }
            printf("CSE Expression : \n");
            m_compiler->gtDispTree(candidate.Expr());
            printf("\n");
        }
#endif // DEBUG

        bool doCSE = PromotionCheck(&candidate);

#ifdef DEBUG

        const int hash = JitConfig.JitCSEHash();

        if ((hash == 0) || (m_compiler->info.compMethodHash() == (unsigned)hash))
        {
            // We can only mask the first 32 CSE attempts, so suppress anything beyond that.
            // Note methods with >= 32 CSEs are currently quite rare.
            //
            if (attempt >= 32)
            {
                doCSE = false;
                JITDUMP(FMT_CSE " attempt %u disabled, out of mask range\n", candidate.CseIndex(), attempt);
            }
            else
            {
                doCSE = ((1 << attempt) & ((unsigned)JitConfig.JitCSEMask())) != 0;
                JITDUMP(FMT_CSE " attempt %u mask 0x%08x: %s\n", candidate.CseIndex(), attempt, JitConfig.JitCSEMask(),
                        doCSE ? "allowed" : "disabled");
            }
        }

        if (m_compiler->verbose)
        {
            if (doCSE)
            {
                printf("\nPromoting CSE:\n");
            }
            else
            {
                printf("Did Not promote this CSE\n");
            }
        }
#endif // DEBUG

        if (doCSE)
        {
            PerformCSE(&candidate);
            madeChanges = true;
        }
    }
}

//------------------------------------------------------------------------
// optExtractSideEffectsForCSE: Extract side effects from a tree that is going
// to be CSE'd. This requires unmarking CSE uses and preserving CSE defs as if
// they were side effects.
//
// Parameters:
//   tree        - The tree containing side effects
//
// Return Value:
//   Tree of side effects.
//
// Remarks:
//   Unlike gtExtractSideEffList, this considers CSE defs to be side effects
//   and also unmarks CSE uses as it proceeds. Additionally, for CSE we are ok
//   with not treating cctor invocations as side effects because we have
//   already handled those specially during CSE.
//
GenTree* Compiler::optExtractSideEffectsForCSE(GenTree* tree)
{
    class Extractor final : public GenTreeVisitor<Extractor>
    {
        GenTree* m_result = nullptr;

    public:
        enum
        {
            DoPreOrder        = true,
            UseExecutionOrder = true
        };

        GenTree* GetResult()
        {
            return m_result;
        }

        Extractor(Compiler* compiler)
            : GenTreeVisitor(compiler)
        {
        }

        fgWalkResult PreOrderVisit(GenTree** use, GenTree* user)
        {
            GenTree* node = *use;

            if (m_compiler->gtTreeHasSideEffects(node, GTF_PERSISTENT_SIDE_EFFECTS, /* ignoreCctors */ true))
            {
                if (m_compiler->gtNodeHasSideEffects(node, GTF_PERSISTENT_SIDE_EFFECTS, /* ignoreCctors */ true))
                {
                    Append(node);
                    return Compiler::WALK_SKIP_SUBTREES;
                }

                // Generally all GT_CALL nodes are considered to have side-effects.
                // So if we get here it must be a helper call that we decided it does
                // not have side effects that we needed to keep.
                assert(!node->OperIs(GT_CALL) || node->AsCall()->IsHelperCall());
            }

            // We also need to unmark CSE nodes. This will fail for CSE defs,
            // those need to be extracted as if they're side effects.
            if (m_compiler->optUnmarkCSE(node))
            {
                // The call to optUnmarkCSE(node) should have cleared any CSE info.
                assert(!IS_CSE_INDEX(node->gtCSEnum));
                return Compiler::WALK_CONTINUE;
            }

            assert(IS_CSE_DEF(node->gtCSEnum));
#ifdef DEBUG
            if (m_compiler->verbose)
            {
                printf("Preserving the CSE def #%02d at ", GET_CSE_INDEX(node->gtCSEnum));
                m_compiler->printTreeID(node);
            }
#endif
            Append(node);
            return Compiler::WALK_SKIP_SUBTREES;
        }

        void Append(GenTree* node)
        {
            if (m_result == nullptr)
            {
                m_result = node;
                return;
            }

            GenTree* comma = m_compiler->gtNewOperNode(GT_COMMA, TYP_VOID, m_result, node);

            // Set the ValueNumber 'gtVNPair' for the new GT_COMMA node
            //
            if ((m_compiler->vnStore != nullptr) && m_result->gtVNPair.BothDefined() && node->gtVNPair.BothDefined())
            {
                ValueNumPair op1Exceptions = m_compiler->vnStore->VNPExceptionSet(m_result->gtVNPair);
                comma->gtVNPair            = m_compiler->vnStore->VNPWithExc(node->gtVNPair, op1Exceptions);
            }

            m_result = comma;
        }
    };

    Extractor extractor(this);
    extractor.WalkTree(&tree, nullptr);

    return extractor.GetResult();
}

//------------------------------------------------------------------------
// optValnumCSE_Heuristic: Perform common sub-expression elimination
//    based on profitabiliy heuristic
//
// Arguments:
//    heurisic -- CSE heuristic to use
//
void Compiler::optValnumCSE_Heuristic(CSE_HeuristicCommon* heuristic)
{
#ifdef DEBUG
    if (verbose)
    {
        printf("\n************ Trees at start of optValnumCSE_Heuristic()\n");
        fgDumpTrees(fgFirstBB, nullptr);
        printf("\n");
    }

    heuristic->Announce();
#endif // DEBUG

    heuristic->Initialize();
    heuristic->SortCandidates();
    heuristic->ConsiderCandidates();
    heuristic->Cleanup();
}

//------------------------------------------------------------------------
// optGetCSEheuristic: created or return the CSE heuristic for this method
//
// Returns:
//    The heuristic that will be used for CSE decisions.
//
CSE_HeuristicCommon* Compiler::optGetCSEheuristic()
{
    if (optCSEheuristic != nullptr)
    {
        return optCSEheuristic;
    }

#ifdef DEBUG

    // Enable optional policies
    //
    // RL hook takes precedence
    //
    if (optCSEheuristic == nullptr)
    {
        bool useRLHook = (JitConfig.JitRLHook() > 0);

        if (useRLHook)
        {
            optCSEheuristic = new (this, CMK_CSE) CSE_HeuristicRLHook(this);
        }
    }

    // then RL
    if (optCSEheuristic == nullptr)
    {
        bool useRLHeuristic = (JitConfig.JitRLCSE() != nullptr);

        if (useRLHeuristic)
        {
            optCSEheuristic = new (this, CMK_CSE) CSE_HeuristicRL(this);
        }
    }

    // then Random
    //
    if (optCSEheuristic == nullptr)
    {
        bool useRandomHeuristic = false;

        if (JitConfig.JitRandomCSE() > 0)
        {
            useRandomHeuristic = true;
        }
        else if (compStressCompile(Compiler::STRESS_MAKE_CSE, MAX_STRESS_WEIGHT))
        {
            useRandomHeuristic = true;
        }

        if (useRandomHeuristic)
        {
            optCSEheuristic = new (this, CMK_CSE) CSE_HeuristicRandom(this);
        }
    }

    // then Replay
    //
    if (optCSEheuristic == nullptr)
    {
        bool useReplayHeuristic = (JitConfig.JitReplayCSE() != nullptr);

        if (useReplayHeuristic)
        {
            optCSEheuristic = new (this, CMK_CSE) CSE_HeuristicReplay(this);
        }
    }

#endif

    // Parameterized (greedy) RL-based heuristic
    //
    if (optCSEheuristic == nullptr)
    {
        bool useGreedyHeuristic = (JitConfig.JitRLCSEGreedy() > 0);

        if (useGreedyHeuristic)
        {
            optCSEheuristic = new (this, CMK_CSE) CSE_HeuristicParameterized(this);
        }
    }

    if (optCSEheuristic == nullptr)
    {
        optCSEheuristic = new (this, CMK_CSE) CSE_Heuristic(this);
    }

    INDEBUG(optCSEheuristic->Announce());
    return optCSEheuristic;
}

//------------------------------------------------------------------------
// optOptimizeValnumCSEs: Perform common sub-expression elimination
//
// Returns:
//    Suitable phase status
//
PhaseStatus Compiler::optOptimizeValnumCSEs()
{
#ifdef DEBUG
    if (optConfigDisableCSE())
    {
        JITDUMP("Disabled by JitNoCSE\n");
        return PhaseStatus::MODIFIED_NOTHING;
    }
#endif

    // Determine which heuristic to use...
    //
    CSE_HeuristicCommon* const heuristic = optGetCSEheuristic();
    INDEBUG(heuristic->Announce());

    optValnumCSE_phase = true;
    optCSEweight       = -1.0f;
    bool madeChanges   = false;

    optValnumCSE_Init();

    if (optValnumCSE_Locate(heuristic))
    {
        optValnumCSE_InitDataFlow();
        optValnumCSE_DataFlow();
        optValnumCSE_Availability();
        optValnumCSE_Heuristic(heuristic);
    }

#ifdef DEBUG
    if (optCSECandidateCount == MAX_CSE_CNT)
    {
        JITDUMP("CSE candidate budget: %u/%u slots; %d repeated occurrences denied a slot.\n", optCSECandidateCount,
                MAX_CSE_CNT, Metrics.CseDeniedCount);
    }
#endif

    optValnumCSE_phase = false;

    return heuristic->MadeChanges() ? PhaseStatus::MODIFIED_EVERYTHING : PhaseStatus::MODIFIED_NOTHING;
}

//------------------------------------------------------------------------
// optIsCSEcandidate: Determine if this tree is a possible CSE candidate
//
// Arguments:
//   tree - tree in question
//   isReturn - true if this tree is part of a return statement.
//    If this is unknown then pass false (also the default value).
//
// Returns:
//   True if so
//
// Notes:
//   Useful to invoke upstream of CSE if you're trying to anticipate what
//   trees might be eligible for CSEs. A return value of false means the
//   tree will not be CSE'd; a return value of true means the tree might
//   be CSE'd.
//
//   Consults the CSE policy that will be used.
//
bool Compiler::optIsCSEcandidate(GenTree* tree, bool isReturn)
{
    return optGetCSEheuristic()->ConsiderTree(tree, isReturn);
}

#ifdef DEBUG
//
// A Debug only method that allows you to control whether the CSE logic is enabled for this method.
//
// If this method returns false then the CSE phase should be performed.
// If the method returns true then the CSE phase should be skipped.
//
bool Compiler::optConfigDisableCSE()
{
    // Next check if DOTNET_JitNoCSE is set and applies to this method
    //
    unsigned jitNoCSE = JitConfig.JitNoCSE();

    if (jitNoCSE > 0)
    {
        unsigned methodCount = Compiler::jitTotalMethodCompiled;
        if ((jitNoCSE & 0xF000000) == 0xF000000)
        {
            unsigned methodCountMask = methodCount & 0xFFF;
            unsigned bitsZero        = (jitNoCSE >> 12) & 0xFFF;
            unsigned bitsOne         = (jitNoCSE >> 0) & 0xFFF;

            if (((methodCountMask & bitsOne) == bitsOne) && ((~methodCountMask & bitsZero) == bitsZero))
            {
                if (verbose)
                {
                    printf(" Disabled by JitNoCSE methodCountMask\n");
                }

                return true; // The CSE phase for this method is disabled
            }
        }
        else if (jitNoCSE <= (methodCount + 1))
        {
            if (verbose)
            {
                printf(" Disabled by JitNoCSE > methodCount\n");
            }

            return true; // The CSE phase for this method is disabled
        }
    }

    return false;
}

//
// A Debug only method that allows you to control whether the CSE logic is enabled for
// a particular CSE in a method
//
// If this method returns false then the CSE should be performed.
// If the method returns true then the CSE should be skipped.
//
bool Compiler::optConfigDisableCSE2()
{
    static unsigned totalCSEcount = 0;

    unsigned jitNoCSE2 = JitConfig.JitNoCSE2();

    totalCSEcount++;

    if (jitNoCSE2 > 0)
    {
        if ((jitNoCSE2 & 0xF000000) == 0xF000000)
        {
            unsigned totalCSEMask = totalCSEcount & 0xFFF;
            unsigned bitsZero     = (jitNoCSE2 >> 12) & 0xFFF;
            unsigned bitsOne      = (jitNoCSE2 >> 0) & 0xFFF;

            if (((totalCSEMask & bitsOne) == bitsOne) && ((~totalCSEMask & bitsZero) == bitsZero))
            {
                if (verbose)
                {
                    printf(" Disabled by jitNoCSE2 Ones/Zeros mask\n");
                }
                return true;
            }
        }
        else if ((jitNoCSE2 & 0xF000000) == 0xE000000)
        {
            unsigned totalCSEMask = totalCSEcount & 0xFFF;
            unsigned disableMask  = jitNoCSE2 & 0xFFF;

            disableMask >>= (totalCSEMask % 12);

            if (disableMask & 1)
            {
                if (verbose)
                {
                    printf(" Disabled by jitNoCSE2 rotating disable mask\n");
                }
                return true;
            }
        }
        else if (jitNoCSE2 <= totalCSEcount)
        {
            if (verbose)
            {
                printf(" Disabled by jitNoCSE2 %d > totalCSEcount %d\n", jitNoCSE2, totalCSEcount);
            }
            return true;
        }
    }
    return false;
}
#endif

void Compiler::optOptimizeCSEs()
{
    if (optCSEstart != BAD_VAR_NUM)
    {
        // CSE being run multiple times so we may need to clean up old
        // information.
        optCleanupCSEs();
    }

    optCSECandidateCount = 0;
    optCSEstart          = lvaCount;

    INDEBUG(optEnsureClearCSEInfo());
    optOptimizeValnumCSEs();
}

/*****************************************************************************
 *
 *  Cleanup after CSE to allow us to run more than once.
 */

void Compiler::optCleanupCSEs()
{
    for (BasicBlock* const block : Blocks())
    {
        // Walk the statement trees in this basic block.
        for (Statement* const stmt : block->NonPhiStatements())
        {
            // We must clear the gtCSEnum field.
            for (GenTree* tree = stmt->GetRootNode(); tree; tree = tree->gtPrev)
            {
                tree->gtCSEnum = NO_CSE;
            }
        }
    }
}

//---------------------------------------------------------------------------
// optSharedConstantCSEEnabled: Returns `true` if shared constant CSE is enabled.
//
// Notes: see `optConstantCSEEnabled` for detecting if general constant CSE is enabled.
//
// static
bool Compiler::optSharedConstantCSEEnabled()
{
    bool enableSharedConstCSE = false;
    int  configValue          = JitConfig.JitConstCSE();

    if (configValue == CONST_CSE_ENABLE_ALL)
    {
        enableSharedConstCSE = true;
    }
#if defined(TARGET_ARMARCH) || defined(TARGET_RISCV64)
    else if (configValue == CONST_CSE_ENABLE_ARM_RISCV64)
    {
        enableSharedConstCSE = true;
    }
#endif // TARGET_ARMARCH || TARGET_RISCV64

    return enableSharedConstCSE;
}

//---------------------------------------------------------------------------
// optConstantCSEEnabled: Returns `true` if constant CSE is enabled.
//
// Notes: see `optSharedConstantCSEEnabled` for detecting if shared constant CSE is enabled.
//
// static
bool Compiler::optConstantCSEEnabled()
{
    bool enableConstCSE = false;
    int  configValue    = JitConfig.JitConstCSE();

    if ((configValue == CONST_CSE_ENABLE_ALL) || (configValue == CONST_CSE_ENABLE_ALL_NO_SHARING))
    {
        enableConstCSE = true;
    }
#if defined(TARGET_ARMARCH) || defined(TARGET_RISCV64)
    else if ((configValue == CONST_CSE_ENABLE_ARM_RISCV64) || (configValue == CONST_CSE_ENABLE_ARM_RISCV64_NO_SHARING))
    {
        enableConstCSE = true;
    }
#endif

    return enableConstCSE;
}

#ifdef DEBUG

/*****************************************************************************
 *
 *  Ensure that all the CSE information in the IR is initialized the way we expect it,
 *  before running a CSE phase. This is basically an assert that optCleanupCSEs() is not needed.
 */

void Compiler::optEnsureClearCSEInfo()
{
    for (BasicBlock* const block : Blocks())
    {
        for (Statement* const stmt : block->NonPhiStatements())
        {
            for (GenTree* tree = stmt->GetRootNode(); tree; tree = tree->gtPrev)
            {
                assert(tree->gtCSEnum == NO_CSE);
            }
        }
    }
}

//------------------------------------------------------------------------
// optPrintCSEDataFlowSet: Print out one of the CSE dataflow sets bbCseGen, bbCseIn, bbCseOut,
// interpreting the bits in a more useful way for the dump.
//
// Arguments:
//    cseDataFlowSet - One of the dataflow sets to display
//    includeBits    - Display the actual bits of the set as well
//
void Compiler::optPrintCSEDataFlowSet(EXPSET_VALARG_TP cseDataFlowSet, bool includeBits /* = true */)
{
    if (includeBits)
    {
        printf("%s ", genES2str(cseLivenessTraits, cseDataFlowSet));
    }

    bool first = true;
    for (unsigned cseIndex = 1; cseIndex <= optCSECandidateCount; cseIndex++)
    {
        unsigned cseAvailBit          = getCSEAvailBit(cseIndex);
        unsigned cseAvailCrossCallBit = getCSEAvailCrossCallBit(cseIndex);

        if (BitVecOps::IsMember(cseLivenessTraits, cseDataFlowSet, cseAvailBit))
        {
            if (!first)
            {
                printf(", ");
            }
            const bool isAvailCrossCall = BitVecOps::IsMember(cseLivenessTraits, cseDataFlowSet, cseAvailCrossCallBit);
            printf(FMT_CSE "%s", cseIndex, isAvailCrossCall ? ".c" : "");
            first = false;
        }
    }
}

#endif // DEBUG
