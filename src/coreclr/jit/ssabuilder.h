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

    unsigned PhiSsaNum = SsaConfig::RESERVED_SSA_NUM;

    unsigned GetSsaNum() const
    {
        return Tree != nullptr ? Tree->GetSsaNum() : PhiSsaNum;
    }

    explicit UseDefLocation(SsaPhi* phi)
        : Block(phi->Block)
        , PhiSsaNum(phi->SsaNum)
    {
    }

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

    // Insert local phis in block metadata and rename definitions and uses.
    void Build();

private:
    static SsaPhi* InsertPhi(Compiler* comp, BasicBlock* block, unsigned lclNum);
    void           AddPhiArg(SsaPhi* phi, unsigned ssaNum, BasicBlock* pred);
    static void    AddNewPhiArg(Compiler* comp, SsaPhi* phi, unsigned ssaNum, BasicBlock* pred);

    // Insert phis for live variables at dominance frontiers.
    void InsertPhiFunctions();

    // Rename all definitions and uses within the compiled method.
    void RenameVariables();
    // Rename all definitions and uses within a block.
    void BlockRenameVariables(BasicBlock* block);
    // Rename the logical local definitions of a store or call.
    void     RenameDef(GenTree* defNode, BasicBlock* block);
    unsigned RenamePushDef(GenTree* defNode, BasicBlock* block, unsigned lclNum, bool isFullDef);
    // Rename a use of a local variable.
    void RenameLclUse(GenTreeLclVarCommon* lclNode, BasicBlock* block);

    // Add inputs for the phis in each successor.
    void AddPhiArgsToSuccessors(BasicBlock* block);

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

    void MarkLiveInBackwards(unsigned lclNum, const UseDefLocation& use, const UseDefLocation& reachingDef);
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

    UseDefLocation FindOrCreateReachingDef(const UseDefLocation& use);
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

    void InsertDef(const UseDefLocation& def);
    bool FinalizeDefs();
    void InsertUse(const UseDefLocation& use);
};
