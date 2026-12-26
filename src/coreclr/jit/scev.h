// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#pragma once

// This file contains the definition of the scalar evolution IR. This IR allows
// representing the values of IR nodes inside loops in a closed form, taking
// into account that they are changing on each loop iteration. The IR is based
// around the following possible operations. At the core is ScevOper::AddRec,
// which represents a value that evolves by an add recurrence. In dumps it is
// described by <loop, start, step> where "loop" is the loop the value is
// evolving in, "start" is the initial value and "step" is the step by which
// the value evolves in every iteration.
//
// See scev.cpp for further documentation.
//
enum class ScevOper
{
    Constant,
    Local,
    ZeroExtend,
    SignExtend,
    Add,
    Sub,
    Mul,
    Lsh,
    AddRec,
};

static bool ScevOperIs(ScevOper oper, ScevOper otherOper)
{
    return oper == otherOper;
}

template <typename... Args>
static bool ScevOperIs(ScevOper oper, ScevOper operFirst, Args... operTail)
{
    return oper == operFirst || ScevOperIs(oper, operTail...);
}

enum class ScevVisit
{
    Abort,
    Continue,
};

struct Scev
{
    const ScevOper  Oper;
    const var_types Type;

    Scev(ScevOper oper, var_types type)
        : Oper(oper)
        , Type(type)
    {
    }

    template <typename... Args>
    bool OperIs(Args... opers)
    {
        return ScevOperIs(Oper, opers...);
    }

    bool TypeIs(var_types type)
    {
        return Type == type;
    }

    bool GetConstantValue(Compiler* comp, int64_t* cns);

#ifdef DEBUG
    void Dump(Compiler* comp);
#endif
    template <typename TVisitor>
    ScevVisit Visit(TVisitor visitor);

    bool IsInvariant();

    Scev* PeelAdditions(int64_t* offset);

    static bool Equals(Scev* left, Scev* right);
};

struct ScevConstant : Scev
{
    ScevConstant(var_types type, int64_t value);

    int64_t Value;
};

struct ScevLocal : Scev
{
    ScevLocal(var_types type, unsigned lclNum, unsigned ssaNum)
        : Scev(ScevOper::Local, type)
        , LclNum(lclNum)
        , SsaNum(ssaNum)
    {
    }

    const unsigned LclNum;
    const unsigned SsaNum;

    bool GetConstantValue(Compiler* comp, int64_t* cns);
};

struct ScevUnop : Scev
{
    ScevUnop(ScevOper oper, var_types type, Scev* op1)
        : Scev(oper, type)
        , Op1(op1)
    {
    }

    Scev* const Op1;
};

struct ScevBinop : ScevUnop
{
    ScevBinop(ScevOper oper, var_types type, Scev* op1, Scev* op2)
        : ScevUnop(oper, type, op1)
        , Op2(op2)
    {
    }

    Scev* const Op2;
};

// Represents a value that evolves by an add recurrence.
// The value at iteration N is Start + N * Step.
// "Start" and "Step" are guaranteed to be invariant in "Loop".
struct ScevAddRec : Scev
{
    ScevAddRec(var_types type, Scev* start, Scev* step DEBUGARG(FlowGraphNaturalLoop* loop))
        : Scev(ScevOper::AddRec, type)
        , Start(start)
        , Step(step) DEBUGARG(Loop(loop))
    {
    }

    Scev* const Start;
    Scev* const Step;
    INDEBUG(FlowGraphNaturalLoop* const Loop);
};

//------------------------------------------------------------------------
// Scev::Visit: Recursively visit all SCEV nodes in the SCEV tree.
//
// Parameters:
//   visitor - Callback with signature Scev* -> ScevVisit.
//
// Returns:
//   ScevVisit::Abort if "visitor" aborted, otherwise ScevVisit::Continue.
//
// Remarks:
//   The visit is done in preorder.
//
template <typename TVisitor>
ScevVisit Scev::Visit(TVisitor visitor)
{
    if (visitor(this) == ScevVisit::Abort)
        return ScevVisit::Abort;

    switch (Oper)
    {
        case ScevOper::Constant:
        case ScevOper::Local:
            break;
        case ScevOper::ZeroExtend:
        case ScevOper::SignExtend:
            return static_cast<ScevUnop*>(this)->Op1->Visit(visitor);
        case ScevOper::Add:
        case ScevOper::Sub:
        case ScevOper::Mul:
        case ScevOper::Lsh:
        {
            ScevBinop* binop = static_cast<ScevBinop*>(this);
            if (binop->Op1->Visit(visitor) == ScevVisit::Abort)
                return ScevVisit::Abort;

            return binop->Op2->Visit(visitor);
        }
        case ScevOper::AddRec:
        {
            ScevAddRec* addrec = static_cast<ScevAddRec*>(this);
            if (addrec->Start->Visit(visitor) == ScevVisit::Abort)
                return ScevVisit::Abort;

            return addrec->Step->Visit(visitor);
        }
        default:
            unreached();
    }

    return ScevVisit::Continue;
}

enum class RelopEvaluationResult
{
    Unknown,
    True,
    False,
};

typedef JitHashTable<GenTree*, JitPtrKeyFuncs<GenTree>, Scev*> ScalarEvolutionMap;

// A structural key for hash-consing SCEV nodes. Child pointers are canonical
// within a ScalarEvolutionContext, so comparing their identities avoids
// recursively walking expression trees on every construction.
struct ScevExpressionKey
{
    ScevOper  Oper;
    var_types Type;
    Scev*     Op1;
    Scev*     Op2;
    int64_t   Value;
    unsigned  LclNum;
    unsigned  SsaNum;
};

struct ScevExpressionKeyFuncs
{
    static bool Equals(const ScevExpressionKey& left, const ScevExpressionKey& right)
    {
        return (left.Oper == right.Oper) && (left.Type == right.Type) && (left.Op1 == right.Op1) &&
               (left.Op2 == right.Op2) && (left.Value == right.Value) && (left.LclNum == right.LclNum) &&
               (left.SsaNum == right.SsaNum);
    }

    static unsigned GetHashCode(const ScevExpressionKey& key)
    {
        auto combine = [](unsigned hash, unsigned value) {
            return hash ^ (value + 0x9e3779b9 + (hash << 6) + (hash >> 2));
        };

        auto hashPointer = [](const Scev* node) {
            uint64_t value = static_cast<uint64_t>(reinterpret_cast<size_t>(node));
            return static_cast<unsigned>(value) ^ static_cast<unsigned>(value >> 32);
        };

        unsigned hash = combine(static_cast<unsigned>(key.Oper), static_cast<unsigned>(key.Type));
        hash = combine(hash, hashPointer(key.Op1));
        hash = combine(hash, hashPointer(key.Op2));
        hash = combine(hash, static_cast<unsigned>(key.Value));
        hash = combine(hash, static_cast<unsigned>(static_cast<uint64_t>(key.Value) >> 32));
        hash = combine(hash, key.LclNum);
        hash = combine(hash, key.SsaNum);
        return hash;
    }
};

typedef JitHashTable<ScevExpressionKey, ScevExpressionKeyFuncs, Scev*> ScevExpressionMap;

struct SimplificationAssumptions
{
    // A bound on the number of times a backedge will be taken; the backedge
    // taken count is <= min(BackEdgeTakenBound).
    Scev**   BackEdgeTakenBound    = nullptr;
    unsigned NumBackEdgeTakenBound = 0;
};

// Scalar evolution is analyzed in the context of a single loop, and are
// computed on-demand by the use of the "Analyze" method on this class, which
// also maintains a cache.
class ScalarEvolutionContext
{
    Compiler*             m_compiler;
    FlowGraphNaturalLoop* m_loop = nullptr;
    ScalarEvolutionMap    m_cache;
    ScevExpressionMap     m_expressionCache;

    // During analysis of PHIs we insert a symbolic node representing the
    // "recurrence"; we use this cache to be able to invalidate things that end
    // up depending on the symbolic node quickly.
    ScalarEvolutionMap m_ephemeralCache;
    bool               m_usingEphemeralCache = false;

    Scev* Analyze(BasicBlock* block, GenTree* tree, int depth);
    Scev* AnalyzeNew(BasicBlock* block, GenTree* tree, int depth);
    Scev* CreateSimpleAddRec(GenTreePhi* headerPhi, ScevLocal* start, BasicBlock* stepDefBlock, GenTree* stepDefData);
    Scev* MakeAddRecFromRecursiveScev(Scev* start, Scev* scev, Scev* recursiveScev);
    Scev* CreateSimpleInvariantScev(GenTree* tree);
    Scev* CreateScevForConstant(GenTreeIntConCommon* tree);

    VNFunc MapRelopToVNFunc(genTreeOps oper, bool isUnsigned);
    bool   MayOverflowBeforeExit(ScevAddRec* lhs, Scev* rhs, VNFunc exitOp, bool isUnsigned);
    bool   AddRecMayOverflow(ScevAddRec* addRec, bool signedBound, const SimplificationAssumptions& assumptions);

    bool Materialize(Scev* scev, bool createIR, GenTree** result, ValueNumPair* resultVN);

public:
    ScalarEvolutionContext(Compiler* comp);

    void ResetForLoop(FlowGraphNaturalLoop* loop);

    ScevConstant* NewConstant(var_types type, int64_t value);
    ScevLocal*    NewLocal(unsigned lclNum, unsigned ssaNum);
    ScevUnop*     NewExtension(ScevOper oper, var_types targetType, Scev* op);
    ScevBinop*    NewBinop(ScevOper oper, Scev* op1, Scev* op2);
    ScevAddRec*   NewAddRec(Scev* start, Scev* step);

    Scev* Analyze(BasicBlock* block, GenTree* tree);

    static const SimplificationAssumptions NoAssumptions;
    Scev* Simplify(Scev* scev, const SimplificationAssumptions& assumptions = NoAssumptions);

    Scev*                 ComputeExitNotTakenCount(BasicBlock* exiting);
    RelopEvaluationResult EvaluateRelop(ValueNum relop);

    GenTree*     Materialize(Scev* scev);
    ValueNumPair MaterializeVN(Scev* scev);
};
