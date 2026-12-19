// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#pragma once
#pragma warning(disable : 4503) // 'identifier' : decorated name length exceeded, name was truncated

#include "compiler.h"
#include "ssarenamestate.h"

typedef int LclVarNum;

// Pair of a local var name eg: V01 and Ssa number; eg: V01_01
typedef std::pair<LclVarNum, int> SsaVarName;

struct UseDefLocation
{
    BasicBlock*    Block = nullptr;
    Statement*     Stmt  = nullptr;
    GenTreeLclVar* Tree  = nullptr;

    UseDefLocation()
    {
    }

    UseDefLocation(BasicBlock* block, Statement* stmt, GenTreeLclVar* tree)
        : Block(block)
        , Stmt(stmt)
        , Tree(tree)
    {
    }
};

// Batch same-local substitutions without a use list or a walk per store.
// Definition arrays must remain stable until Apply completes.
class SsaDefReplacements
{
    Compiler*                                  m_compiler;
    SmallHashTable<LclSsaVarDsc*, unsigned, 4> m_names;

    unsigned Lookup(unsigned lclNum, unsigned ssaNum);

public:
    explicit SsaDefReplacements(Compiler* compiler)
        : m_compiler(compiler)
        , m_names(compiler->getAllocator(CMK_SSA))
    {
    }

    void Remove(GenTreeLclVarCommon* store, unsigned previous);
    void Apply();
};

class SsaBuilder
{
    friend class IncrementalSsaBuilder;

private:
    inline void EndPhase(Phases phase)
    {
        m_compiler->EndPhase(phase);
    }

public:
    // Constructor
    SsaBuilder(Compiler* pCompiler);

    // Declare block parameters, rename local definitions and uses, and
    // bind the incoming edge arguments during the dominator walk.
    void Build();

    static bool RepairClonedBlock(
        Compiler* comp, BasicBlock* prefix, BasicBlock* fast, BasicBlock* slow, BasicBlock* join);

    static bool RepairConditionalResult(Compiler*             comp,
                                        BasicBlock*           prefix,
                                        const UseDefLocation& initial,
                                        const UseDefLocation& update,
                                        const UseDefLocation& result);

private:
    static unsigned NewMemoryName(Compiler* comp)
    {
        return comp->lvMemoryPerSsaData.AllocSsaNum(comp->getAllocator(CMK_SSA));
    }

    void AddBlockArguments(FlowEdge* edge);

#ifdef DEBUG
    void CheckBlockArguments();
#endif

    // Declare the parameters required at each block entry.
    void InsertBlockParameters();

    // Rename all definitions and uses within the compiled method.
    void RenameVariables();
    // Rename all definitions and uses within a block.
    void BlockRenameVariables(BasicBlock* block);
    // Rename the logical local definitions of a store or call.
    void     RenameDef(GenTree* defNode, BasicBlock* block);
    unsigned RenamePushDef(GenTree* defNode, BasicBlock* block, unsigned lclNum, bool isFullDef);
    // Rename a use of a local variable.
    void RenameLclUse(GenTreeLclVarCommon* lclNode, BasicBlock* block);

    // Supply local SSA arguments to successors.
    void AddArgumentsToSuccessors(BasicBlock* block);

    Compiler*      m_compiler;
    CompAllocator  m_allocator;
    SsaRenameState m_renameStack;
};

class IncrementalLiveInBuilder
{
    Compiler*               m_compiler;
    ArrayStack<BasicBlock*> m_queue;

public:
    IncrementalLiveInBuilder(Compiler* comp)
        : m_compiler(comp)
        , m_queue(comp->getAllocator(CMK_SSA))
    {
    }

    void MarkLiveInBackwards(unsigned lclNum, BasicBlock* useBlock, unsigned ssaNum);
};

class IncrementalSsaBuilder
{
    Compiler*                  m_compiler;
    unsigned                   m_lclNum;
    ArrayStack<UseDefLocation> m_defs;
    BitVecTraits               m_poTraits;
    BitVec                     m_defBlocks                  = BitVecOps::UninitVal();
    BitVec                     m_iteratedDominanceFrontiers = BitVecOps::UninitVal();
    IncrementalLiveInBuilder   m_liveInBuilder;

#ifdef DEBUG
    bool m_finalizedDefs = false;
#endif

    unsigned       FindOrCreateReachingDef(const UseDefLocation& use);
    bool           FindReachingDefInBlock(const UseDefLocation& use, BasicBlock* block, UseDefLocation* def);
    bool           FindReachingDefInSameStatement(const UseDefLocation& use, UseDefLocation* def);
public:
    IncrementalSsaBuilder(Compiler* comp, unsigned lclNum)
        : m_compiler(comp)
        , m_lclNum(lclNum)
        , m_defs(comp->getAllocator(CMK_SSA))
        , m_poTraits(0, comp)
        , m_liveInBuilder(comp)
    {
    }

#ifdef DEBUG
    static void CheckMemoryInputs(Compiler* comp);
#endif
    static BlockParameter* MoveParameter(Compiler* comp, BlockParameter* param, BasicBlock* target);
    static void InsertMemoryParameter(Compiler* comp, BasicBlock* target, MemoryKind kind);

    void InsertDef(const UseDefLocation& def);
    bool FinalizeDefs();
    void InsertUse(const UseDefLocation& use);
};
