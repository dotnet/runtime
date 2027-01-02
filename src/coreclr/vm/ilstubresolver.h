// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
//
// File: ILStubResolver.h
//

//


#ifndef __ILSTUBRESOLVER_H__
#define __ILSTUBRESOLVER_H__

#include "stubgen.h"
class ILStubResolver : public DynamicResolver
{
    friend class ILStubCache;
    friend class ILStubLinker;

public:

    // -----------------------------------
    // DynamicResolver interface methods
    // -----------------------------------

    void FreeCompileTimeState();
    void GetJitContext(SecurityControlFlags* pSecurityControlFlags,
                       TypeHandle* pTypeOwner);
    ChunkAllocator* GetJitMetaHeap();
    bool RequiresAccessCheck();
    CORJIT_FLAGS GetJitFlags();

    BYTE* GetCodeInfo(unsigned* pCodeSize, unsigned* pStackSize, CorInfoOptions* pOptions, unsigned* pEHSize);
    SigPointer GetLocalSig();

    STRINGREF* ConstructStringLiteral(mdToken metaTok);
    BOOL IsValidStringRef(mdToken metaTok);
    STRINGREF GetStringLiteral(mdToken metaTok);
    void ResolveToken(mdToken token, ResolvedToken* resolvedToken);
    SigPointer ResolveSignature(mdToken token);
    SigPointer ResolveSignatureForVarArg(mdToken token);
    void GetEHInfo(unsigned EHnumber, CORINFO_EH_CLAUSE* clause);

    static LPCUTF8 GetStubClassName(MethodDesc* pMD);

    MethodDesc* GetDynamicMethod() { LIMITED_METHOD_CONTRACT; return m_pStubMD; }

    // -----------------------------------
    // ILStubResolver-specific methods
    // -----------------------------------
    ILStubResolver();

    bool IsCompiled();
    bool IsILGenerated();

    MethodDesc* GetStubMethodDesc();
    MethodDesc* GetStubTargetMethodDesc();
    COR_ILMETHOD_DECODER* GetILHeader();
    COR_ILMETHOD* GetSoaSourceIL() { LIMITED_METHOD_CONTRACT; return m_pSoaSourceIL; }

#ifndef DACCESS_COMPILE
    void SetTokenLookupMap(TokenLookupMap* pMap);
    void SetJitFlags(CORJIT_FLAGS jitFlags);
    void SetStubMethodDesc(MethodDesc* pStubMD);
    void SetStubTargetMethodDesc(MethodDesc* pStubTargetMD);
    void SetSoaSourceIL(COR_ILMETHOD* pIL) { LIMITED_METHOD_CONTRACT; m_pSoaSourceIL = pIL; }
    void SetStubTargetMethodSig(PCCOR_SIGNATURE pStubTargetMethodSig, DWORD cbStubTargetSigLength);

    COR_ILMETHOD_DECODER* AllocGeneratedIL(size_t cbCode, DWORD cbLocalSig, UINT maxStack);
    COR_ILMETHOD_SECT_EH* AllocEHSect(size_t nClauses);

    COR_ILMETHOD_DECODER* FinalizeILStub(ILStubLinker* sl, CORJIT_FLAGS corJitFlags = CORJIT_FLAGS(CORJIT_FLAGS::CORJIT_FLAG_IL_STUB));
#endif // !DACCESS_COMPILE

    static void StubGenFailed(ILStubResolver* pResolver);

protected:

    enum CompileTimeStatePtrSpecialValues
    {
        ILNotYetGenerated   = 0,
        ILGeneratedAndFreed = 1,
    };

    void ClearCompileTimeState(CompileTimeStatePtrSpecialValues newState);

    //
    // This stuff is only needed during JIT
    //
    struct CompileTimeState
    {
        CompileTimeState() = default;
        ~CompileTimeState() = default;

        COR_ILMETHOD_DECODER   m_ILHeader;
        COR_ILMETHOD_SECT_EH * m_pEHSect;
        SigPointer             m_StubTargetMethodSig;
        TokenLookupMap         m_tokenLookupMap;
    };
    typedef DPTR(struct CompileTimeState) PTR_CompileTimeState;

    PTR_CompileTimeState    m_pCompileTimeState;

    PTR_MethodDesc          m_pStubMD;
    PTR_MethodDesc          m_pStubTargetMD;
    COR_ILMETHOD*          m_pSoaSourceIL = nullptr;
    CORJIT_FLAGS            m_jitFlags;

    // Next resolver in the owning collectible LoaderAllocator's ILStubCache.
    PTR_ILStubResolver      m_pNextCollectibleResolver;
};

struct ILStubGenHolderTraits final
{
    using Type = ILStubResolver*;
    static constexpr Type Default() { return NULL; }

    static void Free(Type resolver) noexcept
    {
        WRAPPER_NO_CONTRACT;
        if (resolver != NULL)
            ILStubResolver::StubGenFailed(resolver);
    }
};

using ILStubGenHolder = LifetimeHolder<ILStubGenHolderTraits>;

#endif // __ILSTUBRESOLVER_H__
