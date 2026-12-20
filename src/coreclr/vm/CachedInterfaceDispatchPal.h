// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#ifndef __CACHEDINTERFACEDISPATCHPAL_H__
#define __CACHEDINTERFACEDISPATCHPAL_H__

#ifdef FEATURE_CACHED_INTERFACE_DISPATCH

extern "C" void RhpInterfaceDispatch();

// One of these is allocated per interface call site. Call sites pass its address to RhpInterfaceDispatch.
//
// The first two fields are a monomorphic cache read by RhpInterfaceDispatch: if the MethodTable of the
// object matches m_pMethodTable, the call goes straight to m_pCode. The writer stores m_pCode first and
// publishes m_pMethodTable with release semantics, so a reader that observes m_pMethodTable also observes
// the matching m_pCode. All other (cell, MethodTable) pairs are cached in a global hashtable.
//
// m_token holds the interface contract (the interface type and slot being called), encoded with
// DispatchToken::ToCachedInterfaceDispatchToken so that its low bit is set. Cells in ReadyToRun images
// start out with m_token == 0, the token is decoded from the import signature on the first call.
// Dictionary cells for methods that are no longer virtual in the version of the code we are running
// against hold the target code address in m_token instead.
struct InterfaceDispatchCell
{
    Volatile<TADDR>  m_pMethodTable;
    PCODE            m_pCode;
    Volatile<TADDR>  m_token;

    void Initialize(DispatchToken token)
    {
        LIMITED_METHOD_CONTRACT;
        m_pMethodTable = 0;
        m_pCode = 0;
        m_token = DispatchToken::ToCachedInterfaceDispatchToken(token);
    }

    void InitializeForDirectTarget(PCODE target)
    {
        LIMITED_METHOD_CONTRACT;
        _ASSERTE((target & 1) == 0);
        m_pMethodTable = 0;
        m_pCode = 0;
        m_token = (TADDR)target;
    }

    bool HasDirectTarget() const
    {
        LIMITED_METHOD_CONTRACT;
        return m_token != 0 && (m_token & 1) == 0;
    }

    PCODE GetDirectTarget() const
    {
        LIMITED_METHOD_CONTRACT;
        _ASSERTE(HasDirectTarget());
        return (PCODE)m_token;
    }

    // Makes later dispatches through the cell call the target directly, for any type.
    void SetDirectTarget(PCODE target)
    {
        LIMITED_METHOD_CONTRACT;
        _ASSERTE((target & 1) == 0);
        m_token = (TADDR)target;
    }

    bool HasToken() const
    {
        LIMITED_METHOD_CONTRACT;
        return (m_token & 1) != 0;
    }

    DispatchToken GetToken() const
    {
        LIMITED_METHOD_CONTRACT;
        _ASSERTE(HasToken());
        return DispatchToken::FromCachedInterfaceDispatchToken(m_token);
    }

    void SetToken(DispatchToken token)
    {
        LIMITED_METHOD_CONTRACT;
        m_token = DispatchToken::ToCachedInterfaceDispatchToken(token);
    }
};

#ifndef DACCESS_COMPILE
// Decodes the method called through a dispatch cell in a ReadyToRun image from the import signature of the cell.
// Returns false if the method is not a vtable method in the version of the code we are running against, in which
// case *ppNonVirtualMD is set instead of *pToken.
bool DecodeReadyToRunDispatchCell(TADDR pCell, DispatchToken * pToken, MethodDesc ** ppNonVirtualMD);

// Gets the code to call for a non-virtual method called from a ReadyToRun image, running the prestub if needed.
// *pCallSiteTarget receives the target that the call site can be patched to, or NULL if it has none yet.
PCODE GetReadyToRunNonVirtualCallTarget(MethodDesc * pMD, TransitionBlock * pTransitionBlock, PCODE * pCallSiteTarget);
#endif // !DACCESS_COMPILE

#endif // FEATURE_CACHED_INTERFACE_DISPATCH

#endif // __CACHEDINTERFACEDISPATCHPAL_H__
