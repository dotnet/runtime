// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#ifndef _PROMOTION_H
#define _PROMOTION_H

#include "compiler.h"
#include "vector.h"

// We limit the max number of fields that can be promoted in a single struct to
// avoid pathological cases (e.g. machine generated code). Furthermore,
// writebacks before struct uses introduce commas with nested trees for each
// field written back, so without a limit we could create arbitrarily deep
// trees.
const int PHYSICAL_PROMOTION_MAX_PROMOTIONS_PER_STRUCT = 64;

// Represents a single replacement of a (field) access into a struct local.
struct Replacement
{
    BasicBlock* ReadBackPlacement = nullptr;
    unsigned    Offset;
    var_types   AccessType;
    unsigned    LclNum = BAD_VAR_NUM;
    // Index in dense set of all replacements
    unsigned ReplacementIndex = BAD_VAR_NUM;
#ifdef DEBUG
    const char* Description = "";
#endif

    Replacement(unsigned offset, var_types accessType)
        : Offset(offset)
        , AccessType(accessType)
    {
    }

    bool Overlaps(unsigned otherStart, unsigned otherSize) const;
};

// Represents information about an aggregate that now has replacements in it.
struct AggregateInfo
{
    jitstd::vector<Replacement> Replacements;
    unsigned                    LclNum;
    // Unpromoted parts of the struct local.
    SegmentList Unpromoted;
    // Min offset in the struct local of the unpromoted part.
    unsigned UnpromotedMin = 0;
    // Max offset in the struct local of the unpromoted part.
    unsigned UnpromotedMax = 0;

    AggregateInfo(CompAllocator alloc, unsigned lclNum)
        : Replacements(alloc)
        , LclNum(lclNum)
        , Unpromoted(alloc)
    {
    }

    bool OverlappingReplacements(unsigned      offset,
                                 unsigned      size,
                                 Replacement** firstReplacement,
                                 Replacement** endReplacement);
};

// Map that stores information about promotions made for each local.
class AggregateInfoMap
{
    jitstd::vector<AggregateInfo*> m_aggregates;
    unsigned                       m_numLocals;
    unsigned*                      m_lclNumToAggregateIndex;

public:
    AggregateInfoMap(CompAllocator allocator, unsigned numLocals);
    void           Add(AggregateInfo* agg);
    AggregateInfo* Lookup(unsigned lclNum);

    jitstd::vector<AggregateInfo*>::iterator begin()
    {
        return m_aggregates.begin();
    }

    jitstd::vector<AggregateInfo*>::iterator end()
    {
        return m_aggregates.end();
    }
};

class Promotion
{
    Compiler* m_compiler;

    friend class LocalUses;
    friend class LocalsUseVisitor;
    friend struct AggregateInfo;
    friend class PromotionLiveness;
    friend class ReplaceVisitor;
    friend class DecompositionPlan;
    friend class SegmentList;

    void            ExplicitlyZeroInitReplacementLocals(unsigned                           lclNum,
                                                        const jitstd::vector<Replacement>& replacements,
                                                        Statement**                        prevStmt);
    void            InsertInitStatement(Statement** prevStmt, GenTree* tree);
    static GenTree* CreateWriteBack(Compiler* compiler, unsigned structLclNum, const Replacement& replacement);
    static GenTree* CreateReadBack(Compiler* compiler, unsigned structLclNum, const Replacement& replacement);

    //------------------------------------------------------------------------
    // BinarySearch:
    //   Find first entry with an equal offset, or bitwise complement of first
    //   entry with a higher offset.
    //
    // Parameters:
    //   vec    - The vector to binary search in
    //   offset - The offset to search for
    //
    // Returns:
    //    Index of the first entry with an equal offset, or bitwise complement of
    //    first entry with a higher offset.
    //
    template <typename T, unsigned(T::*field)>
    static size_t BinarySearch(const jitstd::vector<T>& vec, unsigned offset)
    {
        size_t min = 0;
        size_t max = vec.size();
        while (min < max)
        {
            size_t mid = min + (max - min) / 2;
            if (vec[mid].*field == offset)
            {
                while ((mid > 0) && (vec[mid - 1].*field == offset))
                {
                    mid--;
                }

                return mid;
            }
            if (vec[mid].*field < offset)
            {
                min = mid + 1;
            }
            else
            {
                max = mid;
            }
        }

        return ~min;
    }

    bool HaveCandidateLocals();

    static bool     IsCandidateForPhysicalPromotion(LclVarDsc* dsc);
    static GenTree* EffectiveUser(Compiler::GenTreeStack& ancestors);
    static bool     MapsToParameterRegister(Compiler* comp, unsigned lclNum, unsigned offs, var_types accessType);
public:
    explicit Promotion(Compiler* compiler)
        : m_compiler(compiler)
    {
    }

    PhaseStatus Run();
};

// Class to represent liveness information for a struct local's fields and remainder.
class StructDeaths
{
    BitVec         m_deaths;
    AggregateInfo* m_aggregate = nullptr;

    friend class PromotionLiveness;

private:
    StructDeaths(BitVec deaths, AggregateInfo* agg)
        : m_deaths(deaths)
        , m_aggregate(agg)
    {
    }

public:
    StructDeaths()
        : m_deaths(BitVecOps::UninitVal())
    {
    }

    bool IsRemainderDying() const;
    bool IsReplacementDying(unsigned index) const;
};

struct BasicBlockLiveness;

// Class to compute and track liveness information pertaining promoted structs.
class PromotionLiveness
{
    Compiler*                                               m_compiler;
    AggregateInfoMap&                                       m_aggregates;
    BitVecTraits*                                           m_bvTraits                = nullptr;
    unsigned*                                               m_structLclToTrackedIndex = nullptr;
    unsigned                                                m_numVars                 = 0;
    BasicBlockLiveness*                                     m_bbInfo                  = nullptr;
    BitVec                                                  m_liveIn;
    BitVec                                                  m_ehLiveVars;
    JitHashTable<GenTree*, JitPtrKeyFuncs<GenTree>, BitVec> m_aggDeaths;

public:
    PromotionLiveness(Compiler* compiler, AggregateInfoMap& aggregates)
        : m_compiler(compiler)
        , m_aggregates(aggregates)
        , m_aggDeaths(compiler->getAllocator(CMK_Promotion))
    {
    }

    void         Run();
    bool         IsReplacementUsed(BasicBlock* bb, unsigned structLcl, unsigned replacement);
    bool         IsReplacementDefined(BasicBlock* bb, unsigned structLcl, unsigned replacement);
    bool         IsReplacementLiveIn(BasicBlock* bb, unsigned structLcl, unsigned replacement);
    bool         IsReplacementLiveOut(BasicBlock* bb, unsigned structLcl, unsigned replacement);
    StructDeaths GetDeathsForStructLocal(GenTreeLclVarCommon* use);

private:
    template <typename TOccurrence>
    void MarkUseDef(Statement* stmt, const TOccurrence& occurrence, BitVec& useSet, BitVec& defSet);

    unsigned GetSizeOfLocalAddrDef(Statement* stmt, GenTree* lclAddr);

    void MarkIndex(unsigned index, bool isUse, bool isDef, BitVec& useSet, BitVec& defSet);
    void ComputeUseDefSets();
    void InterBlockLiveness();
    bool PerBlockLiveness(BasicBlock* block);
    void AddHandlerLiveVars(BasicBlock* block, BitVec& ehLiveVars);
    void FillInLiveness();
    void FillInLiveness(BitVec& life, BitVec volatileVars, Statement* stmt, GenTreeLclVarCommon* lcl);
#ifdef DEBUG
    void DumpVarSet(BitVec set, BitVec allVars);
#endif
};

class DecompositionStatementList;
class DecompositionPlan;

class ReplaceVisitor : public GenTreeVisitor<ReplaceVisitor>
{
    friend class DecompositionPlan;

    Promotion*         m_promotion;
    AggregateInfoMap&  m_aggregates;
    PromotionLiveness* m_liveness;
    bool               m_madeChanges       = false;
    bool               m_mayHaveForwardSub = false;
    Statement*         m_currentStmt       = nullptr;
    Statement*         m_nextStmt          = nullptr;
    BasicBlock*        m_currentBlock      = nullptr;

    FlowGraphDfsTree* m_dfsTree;
    BitVecTraits*     m_replacementsTraits;
    BitVecTraits      m_postOrderTraits;
    BitVec*           m_pendingReadBacks;
    BitVec*           m_currentStructFields;
    BitVec            m_requiresAlreadyReadBackOnEntry;
    BitVec            m_requiresReadBackOnExit;

    // Replacements that need to be read back into their locals.
    BitVec m_needsReadBack;
    // Replacements that are up-to-date in their struct home.
    BitVec m_structCurrent;

    // Scratch bit vector used to compute replacements that disagree on status
    // in some predecessors.
    BitVec m_reconcileReadBacks;
    // Replacements that need readbacks in the entry block (parameters/OSR locals).
    BitVec m_entryReadBacks;

    struct ReplacementInfo
    {
        AggregateInfo* Aggregate;
        unsigned       Index;
    };

    ReplacementInfo* m_replacementInfo;

    // Scratch locals that receive remainder bytes of promoted structs stored
    // via GT_STORE_LCL_VARS. They are dead after the statement that defines them,
    // so they are shared between statements.
    jitstd::vector<unsigned> m_remainderScratch;

    unsigned GetRemainderScratch(var_types type, jitstd::vector<unsigned>& usedScratch);

public:
    enum
    {
        DoPostOrder       = true,
        UseExecutionOrder = true,
        ComputeStack      = true,
    };

    ReplaceVisitor(Promotion*         prom,
                   AggregateInfoMap&  aggregates,
                   PromotionLiveness* liveness,
                   FlowGraphDfsTree*  dfsTree);

    void PrepareReadBacks();

    bool MadeChanges()
    {
        return m_madeChanges;
    }

    bool MayHaveForwardSubOpportunity()
    {
        return m_mayHaveForwardSub;
    }

    void StartBlock(BasicBlock* block);
    void EndBlock();
    void StartStatement(Statement* stmt);

    Statement* GetNextStatement() const
    {
        return m_nextStmt;
    }

    fgWalkResult PostOrderVisit(GenTree** use, GenTree* user);

private:
    void PlanReadBacks();
    bool MustMaterializeReadBacks(BasicBlock* block);
    void InsertReadBackAtEnd(BasicBlock* block, unsigned structLclNum, Replacement& rep);

    bool NeedsReadBack(const Replacement& rep) const
    {
        return BitVecOps::IsMember(m_replacementsTraits, m_needsReadBack, rep.ReplacementIndex);
    }

    bool NeedsWriteBack(const Replacement& rep) const
    {
        return !BitVecOps::IsMember(m_replacementsTraits, m_structCurrent, rep.ReplacementIndex);
    }

    void SetNeedsWriteBack(Replacement& rep);
    void ClearNeedsWriteBack(Replacement& rep);
    void SetNeedsReadBack(Replacement& rep);
    void ClearNeedsReadBack(Replacement& rep);

    template <typename Func>
    bool VisitOverlappingReplacements(unsigned lcl, unsigned offs, unsigned size, Func func);

    void      InsertPreStatementReadBacks();
    void      InsertPreStatementReadBackIfNecessary(unsigned aggLclNum, Replacement& rep);
    void      InsertPreStatementWriteBacks();
    GenTree** InsertMidTreeReadBacks(GenTree** use);

    bool ReplaceStructLocal(GenTree* user, GenTree** use, GenTreeLclVarCommon* value);
    bool ReplaceReturnedStructLocal(GenTreeOp* ret, GenTree** use, GenTreeLclVarCommon* value);
    bool ReplaceCallArgWithFieldList(GenTreeCall* call, GenTree** use, GenTreeLclVarCommon* callArg);
    bool CanReplaceCallArgWithFieldListOfReplacements(GenTreeCall* call, CallArg* callArg, GenTreeLclVarCommon* lcl);
    bool CanCopyCallArgFromReplacements(GenTreeCall* call, CallArg* callArg, GenTreeLclVarCommon* lcl);
    GenTreeFieldList* CreateFieldListForStructLocal(GenTreeLclVarCommon* value);
    void              ReadBackAfterCall(GenTreeCall* call, GenTree* user);
    bool              IsPromotedStructLocalDying(GenTreeLclVarCommon* structLcl);
    void              ReplaceLocal(GenTree** use, GenTree* user);
    void              CheckForwardSubForLastUse(unsigned lclNum);
    void              WriteBackBeforeCurrentStatement(unsigned lcl, unsigned offs, unsigned size);
    void              WriteBackBeforeUse(GenTree** use, unsigned lcl, unsigned offs, unsigned size);
    void              MarkForReadBack(GenTreeLclVarCommon* lcl, unsigned size DEBUGARG(const char* reason));

    bool TryDecomposeStructStore(GenTree**            use,
                                 GenTreeLclVarCommon* dstLcl,
                                 Replacement*         dstFirstRep,
                                 Replacement*         dstEndRep,
                                 GenTreeLclVarCommon* srcLcl,
                                 Replacement*         srcFirstRep,
                                 Replacement*         srcEndRep);
    bool TryCreateStoreLclVars(GenTree**            use,
                               GenTreeLclVarCommon* dstLcl,
                               Replacement*         dstFirstRep,
                               Replacement*         dstEndRep);
    void HandleStructStore(GenTree** use);
    bool OverlappingReplacements(GenTreeLclVarCommon* lcl,
                                 Replacement**        firstReplacement,
                                 Replacement**        endReplacement = nullptr);
    void EliminateCommasInBlockOp(GenTree* store, DecompositionStatementList* result);
    void InitFields(GenTreeLclVarCommon* dstStore, Replacement* firstRep, Replacement* endRep, DecompositionPlan* plan);
    void CopyBetweenFields(GenTree*                    store,
                           Replacement*                dstFirstRep,
                           Replacement*                dstEndRep,
                           GenTree*                    src,
                           Replacement*                srcFirstRep,
                           Replacement*                srcEndRep,
                           DecompositionStatementList* statements,
                           DecompositionPlan*          plan);
#ifdef DEBUG
    const char* LastUseString(GenTreeLclVarCommon* lcl, Replacement* rep);
#endif
};

#endif
