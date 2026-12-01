// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.


#include "common.h"
#include "stubmgr.h"
#include "virtualcallstub.h"
#include "dllimportcallback.h"
#include "stubhelpers.h"
#include "asmconstants.h"
#ifdef FEATURE_COMINTEROP
#include "olecontexthelpers.h"
#include "clrtocomcall.h"
#endif

#ifdef LOGGING
const char *GetTType( TraceType tt)
{
    LIMITED_METHOD_CONTRACT;

    switch( tt )
    {
        case TRACE_ENTRY_STUB:                return "TRACE_ENTRY_STUB";
        case TRACE_STUB:                      return "TRACE_STUB";
        case TRACE_UNMANAGED:                 return "TRACE_UNMANAGED";
        case TRACE_MANAGED:                   return "TRACE_MANAGED";
        case TRACE_FRAME_PUSH:                return "TRACE_FRAME_PUSH";
        case TRACE_MGR_PUSH:                  return "TRACE_MGR_PUSH";
        case TRACE_OTHER:                     return "TRACE_OTHER";
        case TRACE_UNJITTED_METHOD:           return "TRACE_UNJITTED_METHOD";
        case TRACE_TRACEPOINT:                return "TRACE_TRACEPOINT";
    }
    return "TRACE_REALLY_WACKED";
}

void LogTraceDestination(const char * szHint, PCODE stubAddr, TraceDestination * pTrace)
{
    LIMITED_METHOD_CONTRACT;
    if (pTrace->GetTraceType() == TRACE_UNJITTED_METHOD)
    {
        MethodDesc * md = pTrace->GetMethodDesc();
        LOG((LF_CORDB, LL_INFO10000, "'%s' yields '%s' to method %p for input %p.\n",
            szHint, GetTType(pTrace->GetTraceType()),
            md, (void*)stubAddr));
    }
    else
    {
        LOG((LF_CORDB, LL_INFO10000, "'%s' yields '%s' to address %p for input %p.\n",
            szHint, GetTType(pTrace->GetTraceType()),
            (void*)pTrace->GetAddress(), (void*)stubAddr));
    }
}
#endif

#ifdef _DEBUG
// Get a string representation of this TraceDestination
// Uses the supplied buffer to store the memory (or may return a string literal).
const CHAR * TraceDestination::DbgToString(SString & buffer)
{
    CONTRACTL
    {
        NOTHROW;
        GC_NOTRIGGER;
        MODE_ANY;
    }
    CONTRACTL_END;

    const CHAR * pValue = "unknown";

#ifndef DACCESS_COMPILE
    if (!StubManager::IsStubLoggingEnabled())
    {
        return "<unavailable while native-debugging>";
    }
    // Now that we know we're not interop-debugging, we can safely call new.
    SUPPRESS_ALLOCATION_ASSERTS_IN_THIS_SCOPE;



    EX_TRY
    {
        switch(this->type)
        {
            case TRACE_ENTRY_STUB:
                buffer.Printf("TRACE_ENTRY_STUB(addr=%p)", (void*)GetAddress());
                pValue = buffer.GetUTF8();
                break;

            case TRACE_STUB:
                buffer.Printf("TRACE_STUB(addr=%p)", (void*)GetAddress());
                pValue = buffer.GetUTF8();
                break;

            case TRACE_UNMANAGED:
                buffer.Printf("TRACE_UNMANAGED(addr=%p)", (void*)GetAddress());
                pValue = buffer.GetUTF8();
                break;

            case TRACE_MANAGED:
                buffer.Printf("TRACE_MANAGED(addr=%p)", (void*)GetAddress());
                pValue = buffer.GetUTF8();
                break;

            case TRACE_UNJITTED_METHOD:
            {
                MethodDesc * md = this->GetMethodDesc();
                buffer.Printf("TRACE_UNJITTED_METHOD(md=%p, %s::%s)", md, md->m_pszDebugClassName, md->m_pszDebugMethodName);
                pValue = buffer.GetUTF8();
            }
                break;

            case TRACE_FRAME_PUSH:
                buffer.Printf("TRACE_FRAME_PUSH(addr=%p)", (void*)GetAddress());
                pValue = buffer.GetUTF8();
                break;

            case TRACE_MGR_PUSH:
                buffer.Printf("TRACE_MGR_PUSH(addr=%p, sm=%s)", (void*)GetAddress(),
                              this->GetStubManager()->DbgGetName());
                pValue = buffer.GetUTF8();
                break;

            case TRACE_TRACEPOINT:
                buffer.Printf("TRACE_TRACEPOINT(type=%s)", DebuggerTracepointHelpers::ToString(GetTracepointType()));
                pValue = buffer.GetUTF8();
                break;

            case TRACE_OTHER:
                pValue = "TRACE_OTHER";
                break;
        }
    }
    EX_CATCH
    {
        pValue = "(OOM while printing TD)";
    }
    EX_END_CATCH
#endif
    return pValue;
}
#endif


void TraceDestination::InitForUnjittedMethod(MethodDesc * pDesc)
{
    CONTRACTL
    {
        GC_NOTRIGGER;
        NOTHROW;
        MODE_ANY;

        PRECONDITION(CheckPointer(pDesc));
    }
    CONTRACTL_END;

    _ASSERTE(pDesc->SanityCheck());

    {
        // If this is a wrapper stub, then find the real method that it will go to and patch that.
        // This is more than just a convenience - converted wrapper MD to real MD is required for correct behavior.
        // Wrapper MDs look like unjitted MethodDescs. So when the debugger patches one,
        // it won't actually bind + apply the patch (it'll wait for the jit-complete instead).
        // But if the wrapper MD is for prejitted code, then we'll never get the Jit-complete.
        // Thus it'll miss the patch completely.
        if (pDesc->IsWrapperStub())
        {
            MethodDesc * pNewDesc = NULL;



#ifndef DACCESS_COMPILE
            EX_TRY
            {
                pNewDesc = pDesc->GetExistingWrappedMethodDesc();
            }
            EX_CATCH
            {
                // In case of an error, we'll just stick w/ the original method desc.
            } EX_END_CATCH
#else
            // @todo - DAC needs this too, but the method is currently not DACized.
            // However, we don't throw here b/c the error may not be fatal.
            // DacNotImpl();
#endif

            if (pNewDesc != NULL)
            {
                pDesc = pNewDesc;

                LOG((LF_CORDB, LL_INFO10000, "TD::UnjittedMethod: wrapper md: %p --> %p\n", pDesc, pNewDesc));

            }
        }
    }


    this->type = TRACE_UNJITTED_METHOD;
    this->pDesc = pDesc;
    this->stubManager = NULL;
}


// Initialize statics.
#ifdef _DEBUG
SString * StubManager::s_pDbgStubManagerLog = NULL;
CrstStatic StubManager::s_DbgLogCrst;

#endif

SPTR_IMPL(StubManager, StubManager, g_pFirstManager);

CrstStatic StubManager::s_StubManagerListCrst;

//-----------------------------------------------------------
// For perf reasons, the stub managers are now kept in a two
// tier system: all stub managers but the VirtualStubManagers
// are in the first tier. A VirtualStubManagerManager takes
// care of all VirtualStubManagers, and is iterated last of
// all. It does a smarter job of looking up the owning
// manager for virtual stubs, checking the current and shared
// appdomains before checking the remaining managers.
//
// Thus, this iterator will run the regular list until it
// hits the end, then it will check the VSMM, then it will
// end.
//-----------------------------------------------------------
class StubManagerIterator
{
  public:
    StubManagerIterator();
    ~StubManagerIterator();

    void Reset();
    BOOL Next();
    PTR_StubManager Current();

  protected:
    enum SMI_State
    {
        SMI_START,
        SMI_NORMAL,
        SMI_VIRTUALCALLSTUBMANAGER,
        SMI_END
    };

    SMI_State               m_state;
    PTR_StubManager m_pCurMgr;
#ifndef DACCESS_COMPILE
    SimpleReadLockHolder    m_lh;
#endif // DACCESS_COMPILE
};

//-----------------------------------------------------------
// Ctor
//-----------------------------------------------------------
StubManagerIterator::StubManagerIterator()
{
    WRAPPER_NO_CONTRACT;
    SUPPORTS_DAC;

    Reset();
}

void StubManagerIterator::Reset()
{
    LIMITED_METHOD_DAC_CONTRACT;
    m_pCurMgr = NULL;
    m_state = SMI_START;
}

//-----------------------------------------------------------
// Ctor
//-----------------------------------------------------------
StubManagerIterator::~StubManagerIterator()
{
    LIMITED_METHOD_DAC_CONTRACT;
}

//-----------------------------------------------------------
// Move to the next element. Iterators are created at
// start-1, so must call Next before using Current
//-----------------------------------------------------------
BOOL StubManagerIterator::Next()
{
    CONTRACTL
    {
        NOTHROW;
        GC_NOTRIGGER;
        MODE_ANY;
#ifndef DACCESS_COMPILE
        CAN_TAKE_LOCK;         // because of SimpleRWLock::TakeReadLock()
#else
        CANNOT_TAKE_LOCK;
#endif
    }
    CONTRACTL_END;

    SUPPORTS_DAC;

    do {
        if (m_state == SMI_START) {
            m_state = SMI_NORMAL;
            m_pCurMgr = StubManager::g_pFirstManager;
        }
        else if (m_state == SMI_NORMAL) {
            if (m_pCurMgr != NULL) {
                m_pCurMgr = m_pCurMgr->m_pNextManager;
            }
            else {
                // If we've reached the end of the regular list of stub managers, then we
                // set the VirtualCallStubManagerManager is the current item (effectively
                // forcing it to always be the last manager checked).
                m_state = SMI_VIRTUALCALLSTUBMANAGER;
                VirtualCallStubManagerManager *pVCSMMgr = VirtualCallStubManagerManager::GlobalManager();
                m_pCurMgr = PTR_StubManager(pVCSMMgr);
#ifndef DACCESS_COMPILE
                m_lh = SimpleRWLock::TakeReadLock(&pVCSMMgr->m_RWLock);
#endif // DACCESS_COMPILE
            }
        }
        else if (m_state == SMI_VIRTUALCALLSTUBMANAGER) {
            m_state = SMI_END;
            m_pCurMgr = NULL;
#ifndef DACCESS_COMPILE
            m_lh.Free();
#endif // DACCESS_COMPILE
        }
    } while (m_state != SMI_END && m_pCurMgr == NULL);

    CONSISTENCY_CHECK(m_state == SMI_END || m_pCurMgr != NULL);
    return (m_state != SMI_END);
}

//-----------------------------------------------------------
// Get the current contents of the iterator
//-----------------------------------------------------------
PTR_StubManager StubManagerIterator::Current()
{
    LIMITED_METHOD_DAC_CONTRACT;
    CONSISTENCY_CHECK(m_state != SMI_START);
    CONSISTENCY_CHECK(m_state != SMI_END);
    CONSISTENCY_CHECK(CheckPointer(m_pCurMgr));

    return m_pCurMgr;
}

#ifndef DACCESS_COMPILE
//-----------------------------------------------------------
//-----------------------------------------------------------
StubManager::StubManager()
  : m_pNextManager(NULL)
{
    LIMITED_METHOD_CONTRACT;
}

//-----------------------------------------------------------
//-----------------------------------------------------------
StubManager::~StubManager()
{
    CONTRACTL {
        NOTHROW;
        GC_NOTRIGGER;
        CAN_TAKE_LOCK;     // StubManager::UnlinkStubManager uses a crst
        PRECONDITION(CheckPointer(this));
    } CONTRACTL_END;

    UnlinkStubManager(this);
}
#endif // #ifndef DACCESS_COMPILE

#ifdef _DEBUG_IMPL
//-----------------------------------------------------------
// Verify that the stub is owned by the given stub manager
// and no other stub manager. If a stub is claimed by multiple managers,
// then the wrong manager may claim ownership and improperly trace the stub.
//-----------------------------------------------------------
BOOL StubManager::IsSingleOwner(PCODE stubAddress, StubManager * pOwner)
{
    STATIC_CONTRACT_NOTHROW;
    STATIC_CONTRACT_GC_NOTRIGGER;
    STATIC_CONTRACT_CAN_TAKE_LOCK;         // courtesy StubManagerIterator

    // ensure this stubmanager owns it.
    _ASSERTE(pOwner != NULL);

    // ensure nobody else does.
    bool ownerFound = false;
    int count = 0;
    StubManagerIterator it;
    while (it.Next())
    {
        // Callers would have iterated till pOwner.
        if (!ownerFound && it.Current() != pOwner)
            continue;

        if (it.Current() == pOwner)
            ownerFound = true;

        if (it.Current()->CheckIsStub_Worker(stubAddress))
        {
            // If you hit this assert, you can tell what 2 stub managers are conflicting by inspecting their vtable.
            CONSISTENCY_CHECK_MSGF((it.Current() == pOwner), ("Stub at %p is owner by multiple managers (%p, %p)",
                (void*) stubAddress, pOwner, it.Current()));
            count++;
        }
        else
        {
            _ASSERTE(it.Current() != pOwner);
        }
    }

    _ASSERTE(ownerFound);

    // We expect pOwner to be the only one to own this stub.
    return (count == 1);
}
#endif



//-----------------------------------------------------------
//-----------------------------------------------------------
BOOL StubManager::CheckIsStub_Worker(PCODE stubStartAddress)
{
    CONTRACTL
    {
        NOTHROW;
        CAN_TAKE_LOCK;     // CheckIsStub_Internal can enter SimpleRWLock
        GC_NOTRIGGER;
    }
    CONTRACTL_END;

    SUPPORTS_DAC;

    // @todo - consider having a single check for null right up front.
    // Though this may cover bugs where stub-managers don't handle bad addresses.
    // And someone could just as easily pass (0x01) as NULL.
    if (stubStartAddress == (PCODE)NULL)
    {
        return FALSE;
    }

    struct Param
    {
        BOOL fIsStub;
        StubManager *pThis;
        TADDR stubStartAddress;
    } param;
    param.fIsStub = FALSE;
    param.pThis = this;
    param.stubStartAddress = stubStartAddress;

    // This may be called from DAC, and DAC + non-DAC have very different
    // exception handling.
#ifdef DACCESS_COMPILE
    PAL_TRY(Param *, pParam, &param)
#else
    Param *pParam = &param;
    EX_TRY
#endif
    {
        SUPPORTS_DAC;

#ifndef DACCESS_COMPILE
        // Use CheckIsStub_Internal may AV. That's ok.
        AVInRuntimeImplOkayHolder AVOkay;
#endif

        // Make a Polymorphic call to derived stub manager.
        // Try to see if this address is for a stub. If the address is
        // completely bogus, then this might fault, so we protect it
        // with SEH.
        pParam->fIsStub = pParam->pThis->CheckIsStub_Internal(pParam->stubStartAddress);
    }
#ifdef DACCESS_COMPILE
    PAL_EXCEPT(EXCEPTION_EXECUTE_HANDLER)
#else
    EX_CATCH
#endif
    {
        LOG((LF_CORDB, LL_INFO10000, "SM::CISWorker: exception indicated addr is bad.\n"));

        param.fIsStub = FALSE;
    }
#ifdef DACCESS_COMPILE
    PAL_ENDTRY
#else
    EX_END_CATCH
#endif

    return param.fIsStub;
}

//-----------------------------------------------------------
// stubAddress may be an invalid address.
//-----------------------------------------------------------
PTR_StubManager StubManager::FindStubManager(PCODE stubAddress)
{
    CONTRACTL
    {
        NOTHROW;
        GC_NOTRIGGER;
        CAN_TAKE_LOCK;             // courtesy StubManagerIterator
    }
    CONTRACTL_END;

    SUPPORTS_DAC;

    StubManagerIterator it;
    while (it.Next())
    {
        if (it.Current()->CheckIsStub_Worker(stubAddress))
        {
            _ASSERTE_IMPL(IsSingleOwner(stubAddress, it.Current()));

            LOG((LF_CORDB, LL_INFO10000, "SM::FSM: %p claims %p\n",
                it.Current(), reinterpret_cast<void*>(stubAddress)));
            return it.Current();
        }
    }

    LOG((LF_CORDB, LL_INFO10000, "SM::FSM: no stub manager claims %p\n",
        reinterpret_cast<void*>(stubAddress)));
    return NULL;
}

//-----------------------------------------------------------
// Given an address, figure out a TraceDestination describing where
// the instructions at that address will eventually transfer execution to.
//-----------------------------------------------------------
BOOL StubManager::TraceStub(PCODE stubStartAddress, TraceDestination *trace)
{
    WRAPPER_NO_CONTRACT;

    StubManagerIterator it;
    while (it.Next())
    {
        StubManager * pCurrent = it.Current();
        if (!pCurrent->CheckIsStub_Worker(stubStartAddress))
            continue;

        LOG((LF_CORDB, LL_INFO10000,
                "StubManager::TraceStub: '%s' (%p) claimed %p.\n", pCurrent->DbgGetName(), pCurrent,
                reinterpret_cast<void*>(stubStartAddress)));

        _ASSERTE_IMPL(IsSingleOwner(stubStartAddress, pCurrent));

        BOOL fValid = pCurrent->DoTraceStub(stubStartAddress, trace);
#ifdef _DEBUG
        if (IsStubLoggingEnabled())
        {
            DbgWriteLog("Doing TraceStub for %p, claimed by '%s' (%p)\n",
                        reinterpret_cast<void*>(stubStartAddress), pCurrent->DbgGetName(), pCurrent);
            if (fValid)
            {
                SUPPRESS_ALLOCATION_ASSERTS_IN_THIS_SCOPE;
                SString buffer;
                DbgWriteLog("  td=%s\n", trace->DbgToString(buffer));
            }
            else
            {
                DbgWriteLog("  stubmanager returned false. Does not expect to call managed code\n");
            }
        } // logging
#endif
        return fValid;
    }

    if (ExecutionManager::IsManagedCode(stubStartAddress))
    {
        LOG((LF_CORDB, LL_INFO10000,
             "StubManager::TraceStub: addr %p is managed code\n",
             reinterpret_cast<void*>(stubStartAddress)));

        trace->InitForManaged(stubStartAddress);

#ifdef _DEBUG
        DbgWriteLog("Doing TraceStub for Address %p is jitted code claimed by codemanager\n",
                    reinterpret_cast<void*>(stubStartAddress));
#endif
        return TRUE;
    }

    LOG((LF_CORDB, LL_INFO10000,
         "StubManager::TraceStub: addr %p unknown. TRACE_OTHER...\n",
         reinterpret_cast<void*>(stubStartAddress)));

#ifdef _DEBUG
    DbgWriteLog("Doing TraceStub for Address %p is unknown!!!\n", reinterpret_cast<void*>(stubStartAddress));
#endif

    trace->InitForOther(stubStartAddress);
    return FALSE;
}

#ifndef DACCESS_COMPILE
BOOL StubManager::TraceTracepoint(DebuggerTracepointArgs *args, TraceDestination *trace)
{
    CONTRACTL
    {
        NOTHROW;
        GC_NOTRIGGER;
        CAN_TAKE_LOCK;
        MODE_ANY;
    }
    CONTRACTL_END;

    _ASSERTE(args != NULL && trace != NULL);

    StubManagerIterator it;
    while (it.Next())
    {
        StubManager *manager = it.Current();
        if (manager->HandlesTracepoint(args))
        {
            BOOL result = manager->DoTraceTracepoint(args, trace);

            LOG((LF_CORDB, LL_INFO10000,
                 "StubManager::TraceTracepoint: %s handled by %s, result=%d\n",
                 DebuggerTracepointHelpers::ToString(args->type),
                 manager->DbgGetName(),
                 result));

            return result;
        }
    }

    LOG((LF_CORDB, LL_INFO10000,
         "StubManager::TraceTracepoint: no manager for %s\n",
         DebuggerTracepointHelpers::ToString(args->type)));

    return FALSE;
}
#endif // !DACCESS_COMPILE

//-----------------------------------------------------------
//-----------------------------------------------------------
BOOL StubManager::FollowTrace(TraceDestination *trace)
{
    STATIC_CONTRACT_NOTHROW;
    STATIC_CONTRACT_GC_NOTRIGGER;

    while (trace->GetTraceType() == TRACE_STUB)
    {
        LOG((LF_CORDB, LL_INFO10000,
             "StubManager::FollowTrace: TRACE_STUB for %p\n",
             reinterpret_cast<void*>(trace->GetAddress())));

        if (!TraceStub(trace->GetAddress(), trace))
        {
            //
            // No stub manager claimed it - it must be an EE helper or something.
            //

            trace->InitForOther(trace->GetAddress());
        }
    }

    LOG_TRACE_DESTINATION(trace, (PCODE)NULL, "StubManager::FollowTrace");

    return trace->GetTraceType() != TRACE_OTHER;
}

#ifndef DACCESS_COMPILE

//-----------------------------------------------------------
//-----------------------------------------------------------
void StubManager::AddStubManager(StubManager *mgr)
{
    WRAPPER_NO_CONTRACT;
    CONSISTENCY_CHECK(CheckPointer(g_pFirstManager, NULL_OK));
    CONSISTENCY_CHECK(CheckPointer(mgr));

    GCX_COOP_NO_THREAD_BROKEN();

    CrstHolder ch(&s_StubManagerListCrst);

    if (g_pFirstManager == NULL)
    {
        g_pFirstManager = mgr;
    }
    else
    {
        mgr->m_pNextManager = g_pFirstManager;
        g_pFirstManager = mgr;
    }

    LOG((LF_CORDB, LL_EVERYTHING, "StubManager::AddStubManager - %p (vptr %p)\n", mgr, (*(PVOID*)mgr)));
}

//-----------------------------------------------------------
// NOTE: The runtime MUST be suspended to use this in a
//       truly safe manner.
//-----------------------------------------------------------
void StubManager::UnlinkStubManager(StubManager *mgr)
{
    STATIC_CONTRACT_GC_NOTRIGGER;
    STATIC_CONTRACT_NOTHROW;
    STATIC_CONTRACT_CAN_TAKE_LOCK;
    CONSISTENCY_CHECK(CheckPointer(g_pFirstManager, NULL_OK));
    CONSISTENCY_CHECK(CheckPointer(mgr));

    CrstHolder ch(&s_StubManagerListCrst);

    StubManager **m = &g_pFirstManager;
    while (*m != NULL)
    {
        if (*m == mgr)
        {
            *m = (*m)->m_pNextManager;
            return;
        }
        m = &(*m)->m_pNextManager;
    }
}

#endif // #ifndef DACCESS_COMPILE

#ifdef DACCESS_COMPILE

//-----------------------------------------------------------
//-----------------------------------------------------------
void
StubManager::EnumMemoryRegions(CLRDataEnumMemoryFlags flags)
{
    SUPPORTS_DAC;
    // Report the global list head.
    DacEnumMemoryRegion(DacGlobalValues()->StubManager__g_pFirstManager,
                        sizeof(TADDR));

    //
    // Report the list contents.
    //

    StubManagerIterator it;
    while (it.Next())
    {
        it.Current()->DoEnumMemoryRegions(flags);
    }
}

//-----------------------------------------------------------
//-----------------------------------------------------------
void
StubManager::DoEnumMemoryRegions(CLRDataEnumMemoryFlags flags)
{
    SUPPORTS_DAC;
    DAC_ENUM_VTHIS();
    EMEM_OUT(("MEM: %p StubManager base\n", dac_cast<TADDR>(this)));
}

#endif // #ifdef DACCESS_COMPILE

//-----------------------------------------------------------
// Initialize the global stub manager service.
//-----------------------------------------------------------
void StubManager::InitializeStubManagers()
{
#if !defined(DACCESS_COMPILE)

#if defined(_DEBUG)
    s_DbgLogCrst.Init(CrstDebuggerHeapLock, (CrstFlags)(CRST_UNSAFE_ANYMODE | CRST_DEBUGGER_THREAD | CRST_TAKEN_DURING_SHUTDOWN));
#endif
    s_StubManagerListCrst.Init(CrstDebuggerHeapLock, (CrstFlags)(CRST_UNSAFE_ANYMODE | CRST_DEBUGGER_THREAD | CRST_TAKEN_DURING_SHUTDOWN));

#endif // !DACCESS_COMPILE
}

#ifdef _DEBUG

//-----------------------------------------------------------
// Should stub-manager logging be enabled?
//-----------------------------------------------------------
bool StubManager::IsStubLoggingEnabled()
{
    // Our current logging impl uses SString, which uses new(), which can't be called
    // on the helper thread. (B/c it may deadlock. See SUPPRESS_ALLOCATION_ASSERTS_IN_THIS_SCOPE)

    // We avoid this by just not logging when native-debugging.
    if (minipal_is_native_debugger_present())
    {
        return false;
    }

    return true;
}


//-----------------------------------------------------------
// Call to reset the log. This is used at the start of a new step-operation.
// pThread is the managed thread doing the stepping.
// It should either be the current thread or the helper thread.
//-----------------------------------------------------------
void StubManager::DbgBeginLog(TADDR addrCallInstruction, TADDR addrCallTarget)
{
#ifndef DACCESS_COMPILE
    CONTRACTL
    {
        NOTHROW;
        GC_NOTRIGGER;
        MODE_ANY;
    }
    CONTRACTL_END;


    // We can't call new() if another thread holds the heap lock and is then suspended by
    // an interop-debugging. Since this is debug-only logging code, we'll just skip
    // it under those cases.
    if (!IsStubLoggingEnabled())
    {
        return;
    }
    // Now that we know we're not interop-debugging, we can safely call new.
    SUPPRESS_ALLOCATION_ASSERTS_IN_THIS_SCOPE;

    {
        CrstHolder ch(&s_DbgLogCrst);
        EX_TRY
        {
            if (s_pDbgStubManagerLog == NULL)
            {
                s_pDbgStubManagerLog = new SString();
            }
            s_pDbgStubManagerLog->Clear();
        }
        EX_CATCH
        {
            DbgFinishLog();
        }
        EX_END_CATCH
    }

    DbgWriteLog("Beginning Step-in. IP after Call instruction is at %p, call target is at %p\n",
        addrCallInstruction, addrCallTarget);
#endif
}

//-----------------------------------------------------------
// Finish logging for this thread.
// pThread is the managed thread doing the stepping.
// It should either be the current thread or the helper thread.
//-----------------------------------------------------------
void StubManager::DbgFinishLog()
{
#ifndef DACCESS_COMPILE
    CONTRACTL
    {
        NOTHROW;
        GC_NOTRIGGER;
        MODE_ANY;
    }
    CONTRACTL_END;

    CrstHolder ch(&s_DbgLogCrst);

    // Since this is just a tool for debugging, we don't care if we call new.
    SUPPRESS_ALLOCATION_ASSERTS_IN_THIS_SCOPE;

    delete s_pDbgStubManagerLog;
    s_pDbgStubManagerLog = NULL;


#endif
}


//-----------------------------------------------------------
// Write an arbitrary string to the log.
//-----------------------------------------------------------
void StubManager::DbgWriteLog(const CHAR *format, ...)
{
#ifndef DACCESS_COMPILE
    CONTRACTL
    {
        NOTHROW;
        GC_NOTRIGGER;
        MODE_ANY;
    }
    CONTRACTL_END;


    if (!IsStubLoggingEnabled())
    {
        return;
    }

    // Since this is just a tool for debugging, we don't care if we call new.
    SUPPRESS_ALLOCATION_ASSERTS_IN_THIS_SCOPE;

    CrstHolder ch(&s_DbgLogCrst);

    if (s_pDbgStubManagerLog == NULL)
    {
        return;
    }

    // Suppress asserts about lossy encoding conversion in SString::Printf
    CHECK chk;
    BOOL fEntered = chk.EnterAssert();

    EX_TRY
    {
        va_list args;
        va_start(args, format);
        s_pDbgStubManagerLog->AppendVPrintf(format, args);
        va_end(args);
    }
    EX_CATCH
    {
    }
    EX_END_CATCH

    if (fEntered) chk.LeaveAssert();
#endif
}



//-----------------------------------------------------------
// Get the log as a string.
//-----------------------------------------------------------
void StubManager::DbgGetLog(SString * pStringOut)
{
#ifndef DACCESS_COMPILE
    CONTRACTL
    {
        NOTHROW;
        GC_NOTRIGGER;
        MODE_ANY;

        PRECONDITION(CheckPointer(pStringOut));
    }
    CONTRACTL_END;

    if (!IsStubLoggingEnabled())
    {
        return;
    }

    // Since this is just a tool for debugging, we don't care if we call new.
    SUPPRESS_ALLOCATION_ASSERTS_IN_THIS_SCOPE;

    CrstHolder ch(&s_DbgLogCrst);

    if (s_pDbgStubManagerLog == NULL)
    {
        return;
    }

    EX_TRY
    {
        pStringOut->Set(*s_pDbgStubManagerLog);
    }
    EX_CATCH
    {
    }
    EX_END_CATCH
#endif
}


#endif // _DEBUG

#ifdef DACCESS_COMPILE
extern "C" void STDCALL ThePreStubPatchLabel(void);
#endif // DACCESS_COMPILE

//-----------------------------------------------------------
//-----------------------------------------------------------
BOOL ThePreStubManager::DoTraceStub(PCODE stubStartAddress, TraceDestination *trace)
{
    CONTRACTL
    {
        NOTHROW;
        GC_NOTRIGGER;
        MODE_ANY;

        PRECONDITION(stubStartAddress != NULL);
        PRECONDITION(CheckPointer(trace));
    }
    CONTRACTL_END;

    //
    // We cannot tell where the stub will end up
    // until after the prestub worker has been run.
    //
#if defined(DACCESS_COMPILE) && defined(TARGET_ARM64) && defined(TARGET_APPLE)
    LOG((LF_CORDB, LL_INFO10000, "TPSM::DoTraceStub: DAC cannot follow the prestub on Apple arm64\n"));
    return FALSE;
#elif defined(DACCESS_COMPILE)
    trace->InitForFramePush(GetEEFuncEntryPoint(ThePreStubPatchLabel));
#else
    trace->InitForTracepoint(DEBUGGER_TRACEPOINT_PRE_STUB);
#endif // DACCESS_COMPILE
    return TRUE;
}

//-----------------------------------------------------------
BOOL ThePreStubManager::CheckIsStub_Internal(PCODE stubStartAddress)
{
    LIMITED_METHOD_DAC_CONTRACT;
    return stubStartAddress == GetPreStubEntryPoint();
}

#ifndef DACCESS_COMPILE
BOOL ThePreStubManager::HandlesTracepoint(DebuggerTracepointArgs *args)
{
    LIMITED_METHOD_CONTRACT;
    return args->type == DEBUGGER_TRACEPOINT_PRE_STUB;
}

BOOL ThePreStubManager::DoTraceTracepoint(DebuggerTracepointArgs *args, TraceDestination *trace)
{
    LIMITED_METHOD_CONTRACT;
    _ASSERTE(HandlesTracepoint(args));
    DebuggerTracepointArgsT1<PCODE> *target = static_cast<DebuggerTracepointArgsT1<PCODE>*>(args);
    trace->InitForStub(target->arg1);
    return TRUE;
}
#endif // !DACCESS_COMPILE


// -------------------------------------------------------
// Stub manager functions & globals
// -------------------------------------------------------

#ifndef FEATURE_PORTABLE_ENTRYPOINTS
SPTR_IMPL(PrecodeStubManager, PrecodeStubManager, g_pManager);

#ifndef DACCESS_COMPILE

/* static */
void PrecodeStubManager::Init()
{
    CONTRACTL
    {
        THROWS;
        GC_NOTRIGGER;
        MODE_ANY;
    }
    CONTRACTL_END

    g_pManager = new PrecodeStubManager();
    StubManager::AddStubManager(g_pManager);
}

#endif // #ifndef DACCESS_COMPILE

BOOL PrecodeStubManager::CheckIsStub_Internal(PCODE stubStartAddress)
{
    CONTRACTL
    {
        THROWS; // address may be bad, so we may AV.
        GC_NOTRIGGER;
        SUPPORTS_DAC;
    }
    CONTRACTL_END;

    auto stubKind = RangeSectionStubManager::GetStubKind(stubStartAddress);
    if (stubKind == STUB_CODE_BLOCK_FIXUPPRECODE)
    {
        return TRUE;
    }
    else if (stubKind == STUB_CODE_BLOCK_STUBPRECODE)
    {
        Precode* pPrecode = Precode::GetPrecodeFromEntryPoint(stubStartAddress);
#ifdef DACCESS_COMPILE
        // The DAC always treats GetPrecodeFromEntryPoint as if the speculative flag is TRUE.
        // so it may return NULL
        if (pPrecode == NULL)
        {
            return FALSE;
        }
#endif

        switch (pPrecode->GetType())
        {
            case PRECODE_STUB:
            case PRECODE_PINVOKE_IMPORT:
            case PRECODE_UMENTRY_THUNK:
#ifdef HAS_THISPTR_RETBUF_PRECODE
            case PRECODE_THISPTR_RETBUF:
#endif // HAS_THISPTR_RETBUF_PRECODE
#ifdef FEATURE_INTERPRETER
            case PRECODE_INTERPRETER:
#endif // FEATURE_INTERPRETER
                return TRUE;
            default:
                return FALSE;
        }
    }
    return FALSE;
}

BOOL PrecodeStubManager::DoTraceStub(PCODE stubStartAddress,
                                     TraceDestination *trace)
{
    CONTRACTL
    {
        INSTANCE_CHECK;
        NOTHROW;
        GC_NOTRIGGER;
        MODE_ANY;
    }
    CONTRACTL_END

    LOG((LF_CORDB, LL_EVERYTHING, "PrecodeStubManager::DoTraceStub called\n"));

    MethodDesc* pMD = NULL;

    {
        // When the target slot points to the fixup part of the fixup precode, we need to compensate
        // for that to get the actual stub address
        Precode* pPrecode = NULL;
        if (RangeSectionStubManager::GetStubKind(stubStartAddress) == STUB_CODE_BLOCK_FIXUPPRECODE)
        {
            pPrecode = Precode::GetPrecodeFromEntryPoint(stubStartAddress - FixupPrecode::FixupCodeOffset, TRUE /* speculative */);
            if (pPrecode != NULL && pPrecode->GetType() != PRECODE_FIXUP)
            {
                pPrecode = NULL;
            }
        }
        if (pPrecode == NULL)
        {
            pPrecode = Precode::GetPrecodeFromEntryPoint(stubStartAddress);
        }

        _ASSERTE(pPrecode != NULL);

        switch (pPrecode->GetType())
        {
        case PRECODE_UMENTRY_THUNK:
            LOG((LF_CORDB, LL_EVERYTHING, "PrecodeStubManager::DoTraceStub called on UMEntryThunk\n"));
            // We never trace through these stubs when stepping through managed code. The reason we handle this at all is so that
            // is so that IsTransitionStub can recognize UMEntryThunks.
            return FALSE;

        case PRECODE_STUB:
            break;

#ifdef HAS_PINVOKE_IMPORT_PRECODE
        case PRECODE_PINVOKE_IMPORT:
#ifndef DACCESS_COMPILE
            trace->InitForTracepoint(DEBUGGER_TRACEPOINT_PINVOKE_IMPORT);
#else
            trace->InitForOther((PCODE)NULL);
#endif
            LOG_TRACE_DESTINATION(trace, stubStartAddress, "PrecodeStubManager::DoTraceStub - PInvoke import");
            return TRUE;
#endif // HAS_PINVOKE_IMPORT_PRECODE

#ifdef HAS_FIXUP_PRECODE
        case PRECODE_FIXUP:
            break;
#endif // HAS_FIXUP_PRECODE

#ifdef HAS_THISPTR_RETBUF_PRECODE
        case PRECODE_THISPTR_RETBUF:
            break;
#endif // HAS_THISPTR_RETBUF_PRECODE

#ifdef FEATURE_INTERPRETER
        case PRECODE_INTERPRETER:
#ifndef DACCESS_COMPILE
            // Bind to the interpreted method rather than patching the precode.
            trace->InitForUnjittedMethod(pPrecode->GetMethodDesc());
            LOG_TRACE_DESTINATION(trace, stubStartAddress, "PrecodeStubManager::DoTraceStub - interpreter");
            return TRUE;
#else
            // The bytecode already exists, so DAC would wait for a compilation notification that never arrives.
            return FALSE;
#endif // !DACCESS_COMPILE
#endif // FEATURE_INTERPRETER

        default:
            _ASSERTE_IMPL(!"DoTraceStub: Unexpected precode type");
            break;
        }

        // check if the method has been jitted
        if (!pPrecode->IsPointingToPrestub())
        {
            trace->InitForStub(pPrecode->GetTarget());
            LOG_TRACE_DESTINATION(trace, stubStartAddress, "PrecodeStubManager::DoTraceStub - code");
            return TRUE;
        }

        pMD = pPrecode->GetMethodDesc();
    }

    _ASSERTE(pMD != NULL);

    // If the method is not IL, then we patch the prestub because no one will ever change the call here at the
    // MethodDesc. If, however, this is an IL method, then we are at risk to have another thread backpatch the call
    // here, so we'd miss if we patched the prestub. Therefore, we go right to the IL method and patch IL offset 0
    // by using TRACE_UNJITTED_METHOD.
    if (!pMD->IsIL() && !pMD->IsILStub())
    {
        trace->InitForStub(GetPreStubEntryPoint());
    }
    else
    {
        trace->InitForUnjittedMethod(pMD);
    }

    LOG_TRACE_DESTINATION(trace, stubStartAddress, "PrecodeStubManager::DoTraceStub - prestub");
    return TRUE;
}

#ifndef DACCESS_COMPILE
BOOL PrecodeStubManager::HandlesTracepoint(DebuggerTracepointArgs *args)
{
    LIMITED_METHOD_CONTRACT;
    return args->type == DEBUGGER_TRACEPOINT_PINVOKE_IMPORT;
}

BOOL PrecodeStubManager::DoTraceTracepoint(DebuggerTracepointArgs *args, TraceDestination *trace)
{
    LIMITED_METHOD_CONTRACT;
    _ASSERTE(HandlesTracepoint(args));
    DebuggerTracepointArgsT1<PCODE> *target = static_cast<DebuggerTracepointArgsT1<PCODE>*>(args);
    trace->InitForUnmanaged(target->arg1);
    return TRUE;
}

BOOL PrecodeStubManager::TraceManager(Thread *thread,
                            TraceDestination *trace,
                            T_CONTEXT *pContext,
                            BYTE **pRetAddr)
{
    CONTRACTL
    {
        NOTHROW;
        GC_NOTRIGGER;
        MODE_ANY;
        PRECONDITION(CheckPointer(thread, NULL_OK));
        PRECONDITION(CheckPointer(trace));
        PRECONDITION(CheckPointer(pContext));
        PRECONDITION(CheckPointer(pRetAddr));
    }
    CONTRACTL_END;

    _ASSERTE(!"Unexpected call to PrecodeStubManager::TraceManager");
    return FALSE;
}
#endif
#endif // !FEATURE_PORTABLE_ENTRYPOINTS

// -------------------------------------------------------
// StubLinkStubManager
// -------------------------------------------------------

SPTR_IMPL(StubLinkStubManager, StubLinkStubManager, g_pManager);

#ifndef DACCESS_COMPILE

// static
void StubLinkStubManager::Init()
{
    CONTRACTL
    {
        THROWS;
        GC_NOTRIGGER;
        MODE_ANY;
    }
    CONTRACTL_END

    g_pManager = new StubLinkStubManager();
    StubManager::AddStubManager(g_pManager);
}

// static
BOOL StubLinkStubManager::TraceDelegateObject(BYTE* pbDel, TraceDestination *trace)
{
    CONTRACTL
    {
        NOTHROW;
        GC_NOTRIGGER;
        MODE_ANY;
    }
    CONTRACTL_END;

    BYTE **ppbDest;

    // If we got here, then we're here b/c we're at the start of a delegate stub
    // need to figure out the kind of delegates we are dealing with.
    BYTE *pbDelInvocationList = *(BYTE **)(pbDel + DelegateObject::GetOffsetOfHelperObject());

    LOG((LF_CORDB,LL_INFO10000, "SLSM::TDO: invocationList: %p\n", pbDelInvocationList));

    if (pbDelInvocationList == NULL || !(*(MethodTable**)pbDelInvocationList)->IsArray())
    {
        // A null invocationList can be one of the following:
        // - Instance closed
        // - Instance open non-virt
        // - Instance open virtual
        // - Static closed
        // - Static open
        // - Unmanaged FtnPtr
        // if _methodPtrAux is 0 the target is in _methodPtr, otherwise the target is _methodPtrAux

        ppbDest = (BYTE **)(pbDel + DelegateObject::GetOffsetOfMethodPtrAux());
        if (*ppbDest == NULL)
        {
            ppbDest = (BYTE **)(pbDel + DelegateObject::GetOffsetOfMethodPtr());

            if (*ppbDest == NULL)
            {
                // it's not looking good, bail out
                LOG((LF_CORDB,LL_INFO10000, "SLSM::TDO: can't trace into it\n"));
                return FALSE;
            }
        }

        LOG((LF_CORDB,LL_INFO10000, "SLSM::TDO: ppbDest: %p *ppbDest:%p\n", ppbDest, *ppbDest));

        BOOL res = StubManager::TraceStub((PCODE) *ppbDest, trace);

        LOG((LF_CORDB,LL_INFO10000, "SLSM::TDO: res: %s, result type: %d\n", res ? "true" : "false", trace->GetTraceType()));

        return res;
    }

    // Otherwise, we're going for the first invoke of the multi case.
    // In order to go to the correct spot, we have just have to fish out
    // slot 0 of the invocation list, and figure out where that's going to,
    // then put a breakpoint there.
    pbDel = *(BYTE**)((ArrayBase *)pbDelInvocationList)->GetDataPtr();
    return TraceDelegateObject(pbDel, trace);
}

#endif // DACCESS_COMPILE

BOOL StubLinkStubManager::CheckIsStub_Internal(PCODE stubStartAddress)
{
    WRAPPER_NO_CONTRACT;
    SUPPORTS_DAC;

    // Forwarded to from RangeSectionStubManager
    return FALSE;
}

typedef DPTR(PTR_MethodDesc) PTR_PTR_MethodDesc;

static PTR_MethodDesc GetStubTargetMethod(PCODE stubStartAddress)
{
    STATIC_CONTRACT_NOTHROW;
    STATIC_CONTRACT_GC_NOTRIGGER;

    TADDR pStubData = PCODEToPINSTR(stubStartAddress);
    return *dac_cast<PTR_PTR_MethodDesc>(pStubData - sizeof(PTR_MethodDesc));
}

BOOL StubLinkStubManager::DoTraceStub(PCODE stubStartAddress,
                                      TraceDestination *trace)
{
    CONTRACTL
    {
        INSTANCE_CHECK;
        NOTHROW;
        GC_NOTRIGGER;
        MODE_ANY;
    }
    CONTRACTL_END

    LOG((LF_CORDB, LL_INFO10000,
         "StubLinkStubManager::DoTraceStub: stubStartAddress=%p\n",
         reinterpret_cast<void*>(stubStartAddress)));

    StubCodeBlockKind kind = RangeSectionStubManager::GetStubKind(stubStartAddress);
    if (kind == STUB_CODE_BLOCK_WRAPPER_STUB)
    {
        trace->InitForManagerPush(stubStartAddress, this);
        LOG_TRACE_DESTINATION(trace, stubStartAddress, "StubLinkStubManager(InstantiatingMethod)::DoTraceStub");
        return TRUE;
    }
    else if (kind == STUB_CODE_BLOCK_SHUFFLE_THUNK)
    {
        trace->InitForManagerPush(stubStartAddress, this);
        LOG_TRACE_DESTINATION(trace, stubStartAddress, "StubLinkStubManager(ShuffleThunk)::DoTraceStub");
        return TRUE;
    }

    LOG((LF_CORDB, LL_INFO10000, "StubLinkStubManager::DoTraceStub: no known target\n"));
    return FALSE;
}

#ifndef DACCESS_COMPILE

static PCODE GetStubTarget(PTR_MethodDesc pTargetMD)
{
    CONTRACTL
    {
        THROWS;
        GC_TRIGGERS;
        MODE_COOPERATIVE;
        PRECONDITION(pTargetMD != NULL);
    }
    CONTRACTL_END;

    NativeCodeVersion targetCode;

#ifdef FEATURE_CODE_VERSIONING
    CodeVersionManager::LockHolder codeVersioningLockHolder;
    ILCodeVersion ilcode = pTargetMD->GetCodeVersionManager()->GetActiveILCodeVersion(pTargetMD);
    targetCode = ilcode.GetActiveNativeCodeVersion(pTargetMD);
#else
    targetCode = NativeCodeVersion(pTargetMD);
#endif

    if (targetCode.IsNull() || targetCode.GetNativeCode() == (PCODE)NULL)
        return (PCODE)NULL;

    return targetCode.GetNativeCode();
}

static BOOL TraceShuffleThunk(
    TraceDestination *trace,
    T_CONTEXT *pContext,
    BYTE **pRetAddr)
{
    CONTRACTL
    {
        MODE_COOPERATIVE;
    }
    CONTRACTL_END;

    *pRetAddr = (BYTE *)StubManagerHelpers::GetReturnAddress(pContext);

    DELEGATEREF orDelegate = (DELEGATEREF)ObjectToOBJECTREF(StubManagerHelpers::GetThisPtr(pContext));
    PCODE destAddr = orDelegate->GetMethodPtrAux();
    LOG((LF_CORDB,LL_INFO10000, "TraceShuffleThunk: ppbDest: %p\n", reinterpret_cast<void*>(destAddr)));

    BOOL res = StubManager::TraceStub(destAddr, trace);
    LOG((LF_CORDB,LL_INFO10000, "TraceShuffleThunk: res: %d, result type: %d\n", res, trace->GetTraceType()));

    return res;
}

BOOL StubLinkStubManager::TraceManager(Thread *thread,
                                       TraceDestination *trace,
                                       T_CONTEXT *pContext,
                                       BYTE **pRetAddr)
{
    CONTRACTL
    {
        INSTANCE_CHECK;
        THROWS;
        GC_TRIGGERS;
        MODE_ANY;
    }
    CONTRACTL_END

    LPVOID pc = (LPVOID)GetIP(pContext);
    *pRetAddr = (BYTE *)StubManagerHelpers::GetReturnAddress(pContext);
    LOG((LF_CORDB,LL_INFO10000, "SLSM:TM %p, retAddr is %p\n", pc, (*pRetAddr)));

    StubCodeBlockKind kind = RangeSectionStubManager::GetStubKind((PCODE)pc);
    if (kind == STUB_CODE_BLOCK_WRAPPER_STUB)
    {
        LOG((LF_CORDB,LL_INFO10000, "SLSM:TM Instantiating method stub\n"));
        PTR_MethodDesc pMD = GetStubTargetMethod((PCODE)pc);
        _ASSERTE(pMD != NULL);

        PCODE target = GetStubTarget(pMD);
        if (target == (PCODE)NULL)
        {
            LOG((LF_CORDB,LL_INFO10000, "SLSM:TM Unable to determine stub target, pMD %p\n", pMD));
            trace->InitForUnjittedMethod(pMD);
            return TRUE;
        }

        trace->InitForManaged(target);
        return TRUE;
    }
    else if (kind == STUB_CODE_BLOCK_SHUFFLE_THUNK)
    {
        LOG((LF_CORDB,LL_INFO10000, "SLSM:TM ShuffleThunk\n"));
        return TraceShuffleThunk(trace, pContext, pRetAddr);
    }

    // Runtime bug if we get here. Did we make a change in StubLinkStubManager::DoTraceStub() that
    // dispatched new stubs to TraceManager without writing the code to handle them?
    _ASSERTE(!"SLSM:TM wasn't expected to handle any other stub types");
    return FALSE;
}

#endif // #ifndef DACCESS_COMPILE

//
// Stub manager for code sections. It forwards the query to the more appropriate
// stub manager, or handles the query itself.
//

SPTR_IMPL(RangeSectionStubManager, RangeSectionStubManager, g_pManager);

#ifndef DACCESS_COMPILE
/* static */
void RangeSectionStubManager::Init()
{
    CONTRACTL
    {
        THROWS;
        GC_NOTRIGGER;
        MODE_ANY;
    }
    CONTRACTL_END

    g_pManager = new RangeSectionStubManager();
    StubManager::AddStubManager(g_pManager);
}
#endif // #ifndef DACCESS_COMPILE

BOOL RangeSectionStubManager::CheckIsStub_Internal(PCODE stubStartAddress)
{
    WRAPPER_NO_CONTRACT;
    SUPPORTS_DAC;

    switch (GetStubKind(stubStartAddress))
    {
    case STUB_CODE_BLOCK_JUMPSTUB:
#ifdef FEATURE_VIRTUAL_STUB_DISPATCH
    case STUB_CODE_BLOCK_VSD_DISPATCH_STUB:
    case STUB_CODE_BLOCK_VSD_RESOLVE_STUB:
    case STUB_CODE_BLOCK_VSD_LOOKUP_STUB:
    case STUB_CODE_BLOCK_VSD_VTABLE_STUB:
#endif // FEATURE_VIRTUAL_STUB_DISPATCH
#ifdef FEATURE_TIERED_COMPILATION
    case STUB_CODE_BLOCK_CALLCOUNTING:
#endif // FEATURE_TIERED_COMPILATION
    case STUB_CODE_BLOCK_WRAPPER_STUB:
    case STUB_CODE_BLOCK_SHUFFLE_THUNK:
    case STUB_CODE_BLOCK_METHOD_CALL_THUNK:
        return TRUE;
    default:
        break;
    }

    return FALSE;
}

BOOL RangeSectionStubManager::DoTraceStub(PCODE stubStartAddress, TraceDestination *trace)
{
    CONTRACTL
    {
        INSTANCE_CHECK;
        NOTHROW;
        GC_NOTRIGGER;
        MODE_ANY;
    }
    CONTRACTL_END

    StubCodeBlockKind kind = GetStubKind(stubStartAddress);
    switch (kind)
    {
#ifdef FEATURE_DYNAMIC_CODE_COMPILED
    case STUB_CODE_BLOCK_JUMPSTUB:
    {
        PCODE jumpTarget = decodeBackToBackJump(stubStartAddress);
        trace->InitForStub(jumpTarget);
        return TRUE;
    }
#endif // FEATURE_DYNAMIC_CODE_COMPILED
#ifdef FEATURE_VIRTUAL_STUB_DISPATCH
    case STUB_CODE_BLOCK_VSD_DISPATCH_STUB:
    case STUB_CODE_BLOCK_VSD_RESOLVE_STUB:
    case STUB_CODE_BLOCK_VSD_LOOKUP_STUB:
    case STUB_CODE_BLOCK_VSD_VTABLE_STUB:
        LOG((LF_CORDB, LL_INFO10000, "RangeSectionStubManager::DoTraceStub: VSD %s stub %p\n", kind == STUB_CODE_BLOCK_VSD_DISPATCH_STUB ? "dispatch" : kind == STUB_CODE_BLOCK_VSD_RESOLVE_STUB ? "resolve" : kind == STUB_CODE_BLOCK_VSD_LOOKUP_STUB ? "lookup" : "vtable", reinterpret_cast<void*>(stubStartAddress)));
        return VirtualCallStubManagerManager::GlobalManager()->DoTraceStub(stubStartAddress, trace);
#endif // FEATURE_VIRTUAL_STUB_DISPATCH
#ifdef FEATURE_TIERED_COMPILATION
    case STUB_CODE_BLOCK_CALLCOUNTING:
    {
        LOG((LF_CORDB, LL_INFO10000, "RangeSectionStubManager::DoTraceStub: call counting stub %p\n", reinterpret_cast<void*>(stubStartAddress)));
        trace->InitForStub(CallCountingManager::GetTargetForMethod(stubStartAddress));
        return TRUE;
    }
#endif // FEATURE_TIERED_COMPILATION
    case STUB_CODE_BLOCK_WRAPPER_STUB:
    case STUB_CODE_BLOCK_SHUFFLE_THUNK:
        return StubLinkStubManager::g_pManager->DoTraceStub(stubStartAddress, trace);

    case STUB_CODE_BLOCK_METHOD_CALL_THUNK:
#ifdef DACCESS_COMPILE
        DacNotImpl();
#else
        trace->InitForTracepoint(DEBUGGER_TRACEPOINT_EXTERNAL_METHOD_FIXUP);
#endif
        return TRUE;

    default:
        break;
    }

    return FALSE;
}

#ifndef DACCESS_COMPILE
BOOL RangeSectionStubManager::HandlesTracepoint(DebuggerTracepointArgs *args)
{
    LIMITED_METHOD_CONTRACT;
    return args->type == DEBUGGER_TRACEPOINT_EXTERNAL_METHOD_FIXUP;
}

BOOL RangeSectionStubManager::DoTraceTracepoint(DebuggerTracepointArgs *args, TraceDestination *trace)
{
    LIMITED_METHOD_CONTRACT;
    _ASSERTE(HandlesTracepoint(args));
    DebuggerTracepointArgsT1<PCODE> *target = static_cast<DebuggerTracepointArgsT1<PCODE>*>(args);
    trace->InitForStub(target->arg1);
    return TRUE;
}
#endif // !DACCESS_COMPILE

#ifdef DACCESS_COMPILE
LPCWSTR RangeSectionStubManager::GetStubManagerName(PCODE addr)
{
    WRAPPER_NO_CONTRACT;

    switch (GetStubKind(addr))
    {
    case STUB_CODE_BLOCK_JUMPSTUB:
        return W("JumpStub");
#ifdef FEATURE_VIRTUAL_STUB_DISPATCH
    case STUB_CODE_BLOCK_VSD_DISPATCH_STUB:
        return W("VSD_DispatchStub");

    case STUB_CODE_BLOCK_VSD_RESOLVE_STUB:
        return W("VSD_ResolveStub");

    case STUB_CODE_BLOCK_VSD_LOOKUP_STUB:
        return W("VSD_LookupStub");

    case STUB_CODE_BLOCK_VSD_VTABLE_STUB:
        return W("VSD_VTableStub");
#endif // FEATURE_VIRTUAL_STUB_DISPATCH
#ifdef FEATURE_TIERED_COMPILATION
    case STUB_CODE_BLOCK_CALLCOUNTING:
        return W("CallCountingStub");
#endif // FEATURE_TIERED_COMPILATION
    case STUB_CODE_BLOCK_WRAPPER_STUB:
        return W("WrapperStub");
    case STUB_CODE_BLOCK_SHUFFLE_THUNK:
        return W("ShuffleThunk");
    case STUB_CODE_BLOCK_METHOD_CALL_THUNK:
        return W("MethodCallThunk");

    default:
        break;
    }

    return W("UnknownRangeSectionStub");
}
#endif // DACCESS_COMPILE

StubCodeBlockKind
RangeSectionStubManager::GetStubKind(PCODE stubStartAddress)
{
    CONTRACTL
    {
        NOTHROW;
        GC_NOTRIGGER;
        MODE_ANY;
    }
    CONTRACTL_END;

    RangeSection * pRS = ExecutionManager::FindCodeRange(stubStartAddress, ExecutionManager::ScanReaderLock);
    if (pRS == NULL)
        return STUB_CODE_BLOCK_UNKNOWN;

    return pRS->_pjit->GetStubCodeBlockKind(pRS, stubStartAddress);
}

//
// This is the stub manager for IL stubs.
//

#ifndef DACCESS_COMPILE

/* static */
void ILStubManager::Init()
{
    CONTRACTL
    {
        THROWS;
        GC_NOTRIGGER;
        MODE_ANY;
    }
    CONTRACTL_END

    StubManager::AddStubManager(new ILStubManager());
}

#endif // #ifndef DACCESS_COMPILE

BOOL ILStubManager::CheckIsStub_Internal(PCODE stubStartAddress)
{
    WRAPPER_NO_CONTRACT;
    SUPPORTS_DAC;

    MethodDesc *pMD = ExecutionManager::GetCodeMethodDesc(stubStartAddress);

    return (pMD != NULL) && pMD->IsILStub();
}

BOOL ILStubManager::DoTraceStub(PCODE stubStartAddress,
                                TraceDestination *trace)
{
    LIMITED_METHOD_CONTRACT;

    LOG((LF_CORDB, LL_EVERYTHING, "ILStubManager::DoTraceStub called\n"));

#ifndef DACCESS_COMPILE

    MethodDesc* pStubMD = ExecutionManager::GetCodeMethodDesc(stubStartAddress);
    if (pStubMD != NULL && pStubMD->AsDynamicMethodDesc()->IsMulticastStub())
    {
        trace->InitForTracepoint(DEBUGGER_TRACEPOINT_MULTICAST_DELEGATE);
    }
    else
    {
        // This call is going out to unmanaged code, either through pinvoke or COM interop.
        trace->InitForManagerPush(stubStartAddress, this);
    }

    LOG_TRACE_DESTINATION(trace, stubStartAddress, "ILStubManager::DoTraceStub");

    return TRUE;

#else // !DACCESS_COMPILE
    trace->InitForOther((PCODE)NULL);
    return FALSE;

#endif // !DACCESS_COMPILE
}

#ifndef DACCESS_COMPILE
BOOL ILStubManager::HandlesTracepoint(DebuggerTracepointArgs *args)
{
    LIMITED_METHOD_CONTRACT;
    return args->type == DEBUGGER_TRACEPOINT_MULTICAST_DELEGATE;
}

BOOL ILStubManager::DoTraceTracepoint(DebuggerTracepointArgs *args, TraceDestination *trace)
{
    LIMITED_METHOD_CONTRACT;
    GCX_ASSERT_COOP();
    _ASSERTE(HandlesTracepoint(args));

    DebuggerTracepointArgsT2<DELEGATEREF, INT32> *invocation =
        static_cast<DebuggerTracepointArgsT2<DELEGATEREF, INT32>*>(args);

    DELEGATEREF delegate = invocation->arg1;
    INT32 index = invocation->arg2;
    INT_PTR count = delegate->GetExtraData();

    _ASSERTE(index >= 0 && index <= count);

    LOG((LF_CORDB, LL_INFO10000,
         "ILStubManager::DoTraceTracepoint: multicast index=%d count=%zu terminal=%d\n",
         index,
         static_cast<size_t>(count),
         index == count));

    // The stub notifies once more after the last delegate returns, nothing left to trace.
    if (index == count)
    {
        return FALSE;
    }

    ArrayBase *invocationList = static_cast<ArrayBase*>(OBJECTREFToObject(delegate->GetHelperObject()));
    _ASSERTE(invocationList->GetComponentSize() == sizeof(OBJECTREF));

    OBJECTREF target = reinterpret_cast<OBJECTREF*>(invocationList->GetDataPtr())[index];

    return StubLinkStubManager::TraceDelegateObject(reinterpret_cast<BYTE*>(OBJECTREFToObject(target)), trace);
}

#ifdef FEATURE_COMINTEROP
static PCODE GetCOMTarget(Object *pThis, CLRToCOMCallInfo *pCLRToCOMCallInfo)
{
    CONTRACTL
    {
        THROWS;
        GC_TRIGGERS;
        MODE_COOPERATIVE;
    }
    CONTRACTL_END;

    // calculate the target interface pointer
    ReleaseHolderAnyMode<IUnknown> pUnk;

    OBJECTREF oref = ObjectToOBJECTREF(pThis);
    GCPROTECT_BEGIN(oref);
    pUnk = ComObject::GetComIPFromRCWThrowing(&oref, pCLRToCOMCallInfo->m_pInterfaceMT);
    GCPROTECT_END();

    LPVOID *lpVtbl = *(LPVOID **)(IUnknown *)pUnk;

    PCODE target = (PCODE)lpVtbl[pCLRToCOMCallInfo->m_cachedComSlot];
    return target;
}

static PCODE GetLateBoundCOMTarget(Object *pThis, CLRToCOMCallInfo *pCLRToCOMCallInfo)
{
    CONTRACTL
    {
        THROWS;
        GC_TRIGGERS;
        MODE_COOPERATIVE;
    }
    CONTRACTL_END;

    // calculate the target interface pointer
    ReleaseHolderAnyMode<IUnknown> pUnk;

    OBJECTREF oref = ObjectToOBJECTREF(pThis);
    GCPROTECT_BEGIN(oref);
    pUnk = ComObject::GetComIPFromRCWThrowing(&oref, pCLRToCOMCallInfo->m_pInterfaceMT);
    GCPROTECT_END();

    LPVOID *lpVtbl = *(LPVOID **)(IUnknown *)pUnk;

#ifdef _DEBUG
    // Make sure that our underlying RCW really has some IDispatch support.
    // We don't use this pointer as we don't want the "default" IDispatch interface.
    // We want the IDispatch pointer that corresponds to the actual interface we're calling on, which may not be the default IDispatch.
    ReleaseHolderAnyMode<IDispatch> pDisp;
    _ASSERTE(SUCCEEDED(((IUnknown *)pUnk)->QueryInterface(IID_IDispatch, (void**)&pDisp)));
#endif

    PCODE target = (PCODE)lpVtbl[6]; // IDispatch::Invoke's slot
    return target;
}
#endif // FEATURE_COMINTEROP

BOOL ILStubManager::TraceManager(Thread *thread,
                                 TraceDestination *trace,
                                 T_CONTEXT *pContext,
                                 BYTE **pRetAddr)
{
    // See code:ILStubCache.CreateNewMethodDesc for the code that sets flags on stub MDs

    PCODE stubIP = GetIP(pContext);
    *pRetAddr = (BYTE *)StubManagerHelpers::GetReturnAddress(pContext);

    DynamicMethodDesc* pStubMD = NonVirtualEntry2MethodDesc(stubIP)->AsDynamicMethodDesc();
    TADDR arg = StubManagerHelpers::GetHiddenArg(pContext);
    Object* pThis = StubManagerHelpers::GetThisPtr(pContext);
    LOG((LF_CORDB, LL_INFO1000, "ILSM::TraceManager: Enter: StubMD %p, HiddenArg %p, ThisPtr %p\n",
        pStubMD, reinterpret_cast<void*>(arg), pThis));

    // See code:ILStubCache.CreateNewMethodDesc for the code that sets flags on stub MDs
    PCODE target = (PCODE)NULL;
    if (pStubMD->IsMulticastStub())
    {
        _ASSERTE(!"We should never get here. Multicast Delegates should not invoke TraceManager.");
        return FALSE;
    }
    else if (pStubMD->IsReversePInvokeStub() || pStubMD->IsCOMToCLRStub())
    {
#ifdef FEATURE_PORTABLE_ENTRYPOINTS
        UNREACHABLE_MSG("Reverse P/Invoke stubs not supported with FEATURE_PORTABLE_ENTRYPOINTS.");
#else // !FEATURE_PORTABLE_ENTRYPOINTS
        // This is reverse P/Invoke or COM-to-CLR stub, the argument is UMEntryThunkData
        UMEntryThunkData *pEntryThunk = (UMEntryThunkData*)arg;
        target = pEntryThunk->GetManagedTarget();
        LOG((LF_CORDB, LL_INFO10000, "ILSM::TraceManager: Reverse P/Invoke or COM-to-CLR case %p\n",
             reinterpret_cast<void*>(target)));

        if (target == (PCODE)NULL)
        {
            LOG((LF_CORDB, LL_INFO1000, "ILSM::TraceManager: No managed target for reverse P/Invoke or COM-to-CLR stub (such as field access stub)\n"));
            return FALSE;
        }

        trace->InitForManaged(target);
#endif // FEATURE_PORTABLE_ENTRYPOINTS
    }
    else if (pStubMD->IsPInvokeDelegateStub())
    {
        // This is forward delegate P/Invoke stub, the argument is undefined
        DelegateObject *pDel = (DelegateObject *)pThis;
        target = pDel->GetMethodPtrAux();

        LOG((LF_CORDB, LL_INFO10000, "ILSM::TraceManager: Forward delegate P/Invoke case %p\n",
             reinterpret_cast<void*>(target)));
        trace->InitForUnmanaged(target);
    }
    else if (pStubMD->IsPInvokeCalliStub())
    {
        // The native target is passed in REG_SECRET_STUB_PARAM, which is the hidden argument register.
        target = (PCODE)arg;
        LOG((LF_CORDB, LL_INFO10000, "ILSM::TraceManager: Unmanaged CALLI case %p\n", reinterpret_cast<void*>(target)));
        trace->InitForUnmanaged(target);
    }
    else if (pStubMD->IsStepThroughStub())
    {
        MethodDesc* pTargetMD = pStubMD->GetILStubResolver()->GetStubTargetMethodDesc();
        if (pTargetMD == NULL)
        {
            LOG((LF_CORDB, LL_INFO1000, "ILSM::TraceManager: Stub has no target to step through to\n"));
            return FALSE;
        }

        LOG((LF_CORDB, LL_INFO1000, "ILSM::TraceManager: Step through to target - %p\n", pTargetMD));
        target = GetStubTarget(pTargetMD);
        if (target == (PCODE)NULL)
            return FALSE;

        trace->InitForManaged(target);
    }
#ifdef FEATURE_VARARGS
    else if (pStubMD->IsPInvokeVarArgStub())
    {
        LOG((LF_CORDB, LL_INFO1000, "ILSM::TraceManager: Hidden argument is MethodDesc\n"));

        // This is a vararg P/Invoke, the argument is the MD.
        MethodDesc *pMD = (MethodDesc *)arg;
        _ASSERTE(pMD->IsPInvoke());

        PInvokeMethodDesc* pNMD = reinterpret_cast<PInvokeMethodDesc*>(pMD);
        _ASSERTE_IMPL(!pNMD->PInvokeTargetIsImportThunk());
        target = (PCODE)pNMD->GetPInvokeTarget();
        LOG((LF_CORDB, LL_INFO10000, "ILSM::TraceManager: Forward P/Invoke case %p\n",
             reinterpret_cast<void*>(target)));
        trace->InitForUnmanaged(target);
    }
#endif // FEATURE_VARARGS
    else if (pStubMD->IsDelegateInvokeMethodStub())
    {
        if (pThis == NULL)
            return FALSE;

        LOG((LF_CORDB, LL_INFO1000, "ILSM::TraceManager: Delegate Invoke Method\n"));
        return StubLinkStubManager::TraceDelegateObject((BYTE*)pThis, trace);
    }
    else if (pStubMD->IsDelegateShuffleThunk())
    {
        LOG((LF_CORDB, LL_INFO1000, "ILSM::TraceManager: Delegate Shuffle Thunk\n"));
        return TraceShuffleThunk(trace, pContext, pRetAddr);
    }
    else
    {
        LOG((LF_CORDB, LL_INFO1000, "ILSM::TraceManager: No known target, IL Stub is a leaf\n"));
        // There's no "target" so we have nowhere to tell the debugger to move the breakpoint.
        return FALSE;
    }

    return TRUE;
}
#endif //!DACCESS_COMPILE

//
// This is the stub manager for PInvoke stubs.
//

#ifndef DACCESS_COMPILE

/* static */
void PInvokeStubManager::Init()
{
    CONTRACTL
    {
        THROWS;
        GC_NOTRIGGER;
        MODE_ANY;
    }
    CONTRACTL_END

    StubManager::AddStubManager(new PInvokeStubManager());
}

#endif // #ifndef DACCESS_COMPILE

BOOL PInvokeStubManager::CheckIsStub_Internal(PCODE stubStartAddress)
{
    WRAPPER_NO_CONTRACT;
    SUPPORTS_DAC;

    MethodDesc *pMD = ExecutionManager::GetCodeMethodDesc(stubStartAddress);

    return (pMD != NULL) && pMD->IsPInvoke();
}

BOOL PInvokeStubManager::DoTraceStub(PCODE stubStartAddress,
                                     TraceDestination *trace)
{
    LIMITED_METHOD_CONTRACT;

    LOG((LF_CORDB, LL_EVERYTHING, "PInvokeStubManager::DoTraceStub called\n"));

#ifndef DACCESS_COMPILE

    MethodDesc* pMD = ExecutionManager::GetCodeMethodDesc(stubStartAddress);
    if (pMD == NULL || !pMD->IsPInvoke())
    {
        LOG((LF_CORDB, LL_INFO1000, "PISM::DoTraceStub: Not a PInvoke stub\n"));
        return FALSE;
    }

    PInvokeMethodDesc* pNMD = reinterpret_cast<PInvokeMethodDesc*>(pMD);
    PCODE target = (PCODE)pNMD->GetPInvokeTarget();
    LOG((LF_CORDB, LL_INFO10000, "PISM::DoTraceStub: PInvoke target %p\n", reinterpret_cast<void*>(target)));
#if defined(TARGET_UNIX) && defined(HAS_PINVOKE_IMPORT_PRECODE)
    // An unresolved target is runtime precode, not the final native destination.
    // Follow it so image-mapped import precode uses the shared tracepoint.
    if (target == (PCODE)pNMD->GetPInvokeImportThunkGlue()->GetEntryPoint())
    {
        trace->InitForStub(target);
    }
    else
#endif // TARGET_UNIX && HAS_PINVOKE_IMPORT_PRECODE
    {
        // Note: The PInvoke target may not yet be resolved if it uses lazy binding
        // (PRECODE_PINVOKE_IMPORT). In that case, GetPInvokeTarget() returns the
        // precode address. There is a narrow race where the target gets resolved
        // between this read and the debugger setting a breakpoint, but this is
        // low priority to address.
        trace->InitForUnmanaged(target);
    }

    LOG_TRACE_DESTINATION(trace, target, "PInvokeStubManager::DoTraceStub");

    return TRUE;

#else // !DACCESS_COMPILE
    trace->InitForOther((PCODE)NULL);
    return FALSE;

#endif // !DACCESS_COMPILE
}

#ifdef FEATURE_COMINTEROP

//
// This is the stub manager for CLR->COM calls.
//

#ifndef DACCESS_COMPILE

/* static */
void CLRToCOMStubManager::Init()
{
    CONTRACTL
    {
        THROWS;
        GC_NOTRIGGER;
        MODE_ANY;
    }
    CONTRACTL_END

    StubManager::AddStubManager(new CLRToCOMStubManager());
}

#endif // #ifndef DACCESS_COMPILE

BOOL CLRToCOMStubManager::CheckIsStub_Internal(PCODE stubStartAddress)
{
    WRAPPER_NO_CONTRACT;
    SUPPORTS_DAC;

    MethodDesc *pMD = ExecutionManager::GetCodeMethodDesc(stubStartAddress);

    return (pMD != NULL) && pMD->IsCLRToCOMCall();
}

BOOL CLRToCOMStubManager::DoTraceStub(PCODE stubStartAddress,
                                      TraceDestination *trace)
{
    LIMITED_METHOD_CONTRACT;

    LOG((LF_CORDB, LL_EVERYTHING, "CLRToCOMStubManager::DoTraceStub called\n"));

#ifndef DACCESS_COMPILE

    // The target of a CLR->COM call is derived from the RCW being called on, so it
    // can only be computed once the call is actually made. Ask the debugger to run
    // to the start of the stub and call back into TraceManager.
    trace->InitForManagerPush(stubStartAddress, this);

    LOG_TRACE_DESTINATION(trace, stubStartAddress, "CLRToCOMStubManager::DoTraceStub");

    return TRUE;

#else // !DACCESS_COMPILE
    trace->InitForOther((PCODE)NULL);
    return FALSE;

#endif // !DACCESS_COMPILE
}

#ifndef DACCESS_COMPILE
BOOL CLRToCOMStubManager::TraceManager(Thread *thread,
                                       TraceDestination *trace,
                                       T_CONTEXT *pContext,
                                       BYTE **pRetAddr)
{
    CONTRACTL
    {
        THROWS;
        GC_TRIGGERS;
        MODE_COOPERATIVE;
    }
    CONTRACTL_END;

    PCODE stubIP = GetIP(pContext);
    *pRetAddr = (BYTE *)StubManagerHelpers::GetReturnAddress(pContext);

    MethodDesc *pMD = NonVirtualEntry2MethodDesc(stubIP);
    if (pMD == NULL || !pMD->IsCLRToCOMCall())
    {
        LOG((LF_CORDB, LL_INFO1000, "CTCSM::TraceManager: Not a CLR->COM call\n"));
        return FALSE;
    }

    _ASSERTE(!pMD->IsStatic() && !pMD->IsCtor() && "Static methods and constructors are not supported for built-in classic COM");

    DWORD dwStubFlags;
    CLRToCOMCallInfo *pInfo = CLRToCOMCall::PopulateCLRToCOMCallMethodDesc(pMD, &dwStubFlags);

    if (SF_IsCOMEventCallStub(dwStubFlags))
    {
        // COM event calls don't call out to COM directly, they forward to a managed
        // event provider method instead.
        MethodDesc *pEventProviderMD = pInfo->m_pEventProviderMD;
        if (pEventProviderMD == NULL)
        {
            LOG((LF_CORDB, LL_INFO1000, "CTCSM::TraceManager: COM event call has no target\n"));
            return FALSE;
        }

        PCODE target = GetStubTarget(pEventProviderMD);
        if (target == (PCODE)NULL)
            return FALSE;

        LOG((LF_CORDB, LL_INFO10000, "CTCSM::TraceManager: COM event call case %p\n", reinterpret_cast<void*>(target)));
        trace->InitForManaged(target);
        return TRUE;
    }

    Object *pThis = StubManagerHelpers::GetThisPtr(pContext);
    if (pThis == NULL)
    {
        LOG((LF_CORDB, LL_INFO1000, "CTCSM::TraceManager: No 'this' object to compute the COM target from\n"));
        return FALSE;
    }

    PCODE target = SF_IsCOMLateBoundStub(dwStubFlags) ? GetLateBoundCOMTarget(pThis, pInfo) : GetCOMTarget(pThis, pInfo);
    LOG((LF_CORDB, LL_INFO10000, "CTCSM::TraceManager: CLR-to-COM case %p\n", reinterpret_cast<void*>(target)));
    trace->InitForUnmanaged(target);

    return TRUE;
}
#endif // !DACCESS_COMPILE

#endif // FEATURE_COMINTEROP

#ifdef FEATURE_VARARGS

#ifndef DACCESS_COMPILE

/* static */
void InteropDispatchStubManager::Init()
{
    CONTRACTL
    {
        THROWS;
        GC_NOTRIGGER;
        MODE_ANY;
    }
    CONTRACTL_END

    StubManager::AddStubManager(new InteropDispatchStubManager());
}

#endif // #ifndef DACCESS_COMPILE

#ifndef DACCESS_COMPILE
static BOOL IsVarargPInvokeStub(PCODE stubStartAddress)
{
    LIMITED_METHOD_CONTRACT;

    if (stubStartAddress == GetEEFuncEntryPoint(VarargPInvokeStub))
        return TRUE;

#if !defined(TARGET_X86) && !defined(TARGET_ARM64)
    if (stubStartAddress == GetEEFuncEntryPoint(VarargPInvokeStub_RetBuffArg))
        return TRUE;
#endif

    return FALSE;
}
#endif // #ifndef DACCESS_COMPILE

BOOL InteropDispatchStubManager::CheckIsStub_Internal(PCODE stubStartAddress)
{
    WRAPPER_NO_CONTRACT;
    //@dbgtodo dharvey implement DAC support

#ifndef DACCESS_COMPILE
    if (IsVarargPInvokeStub(stubStartAddress))
    {
        return true;
    }
#endif // !DACCESS_COMPILE
    return false;
}

BOOL InteropDispatchStubManager::DoTraceStub(PCODE stubStartAddress, TraceDestination *trace)
{
    LIMITED_METHOD_CONTRACT;

    LOG((LF_CORDB, LL_EVERYTHING, "InteropDispatchStubManager::DoTraceStub called\n"));

#ifndef DACCESS_COMPILE
     _ASSERTE(CheckIsStub_Internal(stubStartAddress));

    trace->InitForManagerPush(stubStartAddress, this);

    LOG_TRACE_DESTINATION(trace, stubStartAddress, "InteropDispatchStubManager::DoTraceStub");

    return TRUE;

#else // !DACCESS_COMPILE
    trace->InitForOther((PCODE)NULL);
    return FALSE;

#endif // !DACCESS_COMPILE
}

#ifndef DACCESS_COMPILE

BOOL InteropDispatchStubManager::TraceManager(Thread *thread,
                                              TraceDestination *trace,
                                              T_CONTEXT *pContext,
                                              BYTE **pRetAddr)
{
    CONTRACTL
    {
        THROWS;
        GC_TRIGGERS;
        MODE_COOPERATIVE;
    }
    CONTRACTL_END;

    *pRetAddr = (BYTE *)StubManagerHelpers::GetReturnAddress(pContext);

    TADDR arg = StubManagerHelpers::GetHiddenArg(pContext);

    // IL stub may not exist at this point so we init directly for the target (TODO?)
    PCODE stubIP = GetIP(pContext);
    if (IsVarargPInvokeStub(stubIP))
    {
        PInvokeMethodDesc *pNMD = (PInvokeMethodDesc *)arg;
        PCODE target = (PCODE)pNMD->GetPInvokeTarget();

        LOG((LF_CORDB, LL_INFO10000, "IDSM::TraceManager: Vararg P/Invoke case %p\n",
             reinterpret_cast<void*>(target)));
        trace->InitForUnmanaged(target);
    }

    return TRUE;
}
#endif //!DACCESS_COMPILE
#endif // FEATURE_VARARGS

#ifdef TARGET_X86

#if !defined(DACCESS_COMPILE)

// static
void TailCallStubManager::Init()
{
    CONTRACTL
    {
        THROWS;
        GC_NOTRIGGER;
        MODE_ANY;
    }
    CONTRACTL_END

    StubManager::AddStubManager(new TailCallStubManager());
}

bool TailCallStubManager::IsTailCallJitHelper(PCODE code)
{
    LIMITED_METHOD_CONTRACT;

    return code == GetEEFuncEntryPoint(JIT_TailCall);
}

#endif // !DACCESS_COMPILED

BOOL TailCallStubManager::CheckIsStub_Internal(PCODE stubStartAddress)
{
    LIMITED_METHOD_DAC_CONTRACT;

    bool fIsStub = false;

#if !defined(DACCESS_COMPILE)
    fIsStub = IsTailCallJitHelper(stubStartAddress);
#endif // !DACCESS_COMPILE

    return fIsStub;
}

#if !defined(DACCESS_COMPILE)

EXTERN_C void STDCALL JIT_TailCallLeave();
EXTERN_C void STDCALL JIT_TailCallVSDLeave();

BOOL TailCallStubManager::TraceManager(Thread * pThread,
                                       TraceDestination * pTrace,
                                       T_CONTEXT * pContext,
                                       BYTE ** ppRetAddr)
{
    WRAPPER_NO_CONTRACT;
    TADDR esp = GetSP(pContext);
    TADDR ebp = GetFP(pContext);

    // Check if we are stopped at the beginning of JIT_TailCall().
    if (GetIP(pContext) == GetEEFuncEntryPoint(JIT_TailCall))
    {
        // There are two cases in JIT_TailCall().  The first one is a normal tail call.
        // The second one is a tail call to a virtual method.
        *ppRetAddr = *(reinterpret_cast<BYTE **>(ebp + sizeof(SIZE_T)));

        // Check whether this is a VSD tail call.
        SIZE_T flags = *(reinterpret_cast<SIZE_T *>(esp + JIT_TailCall_StackOffsetToFlags));
        if (flags & 0x2)
        {
            // This is a VSD tail call.
            pTrace->InitForManagerPush(GetEEFuncEntryPoint(JIT_TailCallVSDLeave), this);
            return TRUE;
        }
        else
        {
            // This is not a VSD tail call.
            pTrace->InitForManagerPush(GetEEFuncEntryPoint(JIT_TailCallLeave), this);
            return TRUE;
        }
    }
    else
    {
        if (GetIP(pContext) == GetEEFuncEntryPoint(JIT_TailCallLeave))
        {
            // This is the simple case.  The tail call goes directly to the target.  There won't be an
            // explicit frame on the stack.  We should be right at the return instruction which branches to
            // the call target.  The return address is stored in the second leafmost stack slot.
            *ppRetAddr = *(reinterpret_cast<BYTE **>(esp + sizeof(SIZE_T)));
        }
        else
        {
            _ASSERTE(GetIP(pContext) == GetEEFuncEntryPoint(JIT_TailCallVSDLeave));

            // This is the VSD case.  The tail call goes through a assembly helper function which sets up
            // and tears down an explicit frame.  In this case, the return address is at the same place
            // as on entry to JIT_TailCall().
            *ppRetAddr = *(reinterpret_cast<BYTE **>(ebp + sizeof(SIZE_T)));
        }

        // In both cases, the target address is stored in the leafmost stack slot.
        pTrace->InitForStub((PCODE)*reinterpret_cast<SIZE_T *>(esp));
        return TRUE;
    }
}

#endif // !DACCESS_COMPILE

BOOL TailCallStubManager::DoTraceStub(PCODE stubStartAddress, TraceDestination *trace)
{
    WRAPPER_NO_CONTRACT;

    LOG((LF_CORDB, LL_EVERYTHING, "TailCallStubManager::DoTraceStub called\n"));

    BOOL fResult = FALSE;

    // Make sure we are stopped at the beginning of JIT_TailCall().
    _ASSERTE(CheckIsStub_Internal(stubStartAddress));
    trace->InitForManagerPush(stubStartAddress, this);
    fResult = TRUE;

    LOG_TRACE_DESTINATION(trace, stubStartAddress, "TailCallStubManager::DoTraceStub");
    return fResult;
}

#endif // TARGET_X86

#ifndef DACCESS_COMPILE

/* static */
void AsyncThunkStubManager::Init()
{
    CONTRACTL
    {
        THROWS;
        GC_NOTRIGGER;
        MODE_ANY;
    }
    CONTRACTL_END

    StubManager::AddStubManager(new AsyncThunkStubManager());
}

#endif // #ifndef DACCESS_COMPILE

BOOL AsyncThunkStubManager::CheckIsStub_Internal(PCODE stubStartAddress)
{
    WRAPPER_NO_CONTRACT;
    SUPPORTS_DAC;

    MethodDesc *pMD = ExecutionManager::GetCodeMethodDesc(stubStartAddress);

    return (pMD != NULL) && pMD->IsAsyncThunkMethod() && !pMD->SupportsAsyncVersionCodegen();
}

BOOL AsyncThunkStubManager::DoTraceStub(PCODE stubStartAddress, TraceDestination *trace)
{
    LIMITED_METHOD_CONTRACT;

    LOG((LF_CORDB, LL_EVERYTHING, "AsyncThunkStubManager::DoTraceStub called\n"));

#ifndef DACCESS_COMPILE
     _ASSERTE(CheckIsStub_Internal(stubStartAddress));

    trace->InitForManagerPush(stubStartAddress, this);

    LOG_TRACE_DESTINATION(trace, stubStartAddress, "AsyncThunkStubManager::DoTraceStub");

    return TRUE;

#else // !DACCESS_COMPILE
    trace->InitForOther((PCODE)NULL);
    return FALSE;

#endif // !DACCESS_COMPILE
}

#ifndef DACCESS_COMPILE

BOOL AsyncThunkStubManager::TraceManager(Thread *thread,
                                         TraceDestination *trace,
                                         T_CONTEXT *pContext,
                                         BYTE **pRetAddr)
{
    PCODE stubIP = GetIP(pContext);
    *pRetAddr = (BYTE *)StubManagerHelpers::GetReturnAddress(pContext);

    MethodDesc* pMD = NonVirtualEntry2MethodDesc(stubIP);
    if (pMD->IsAsyncThunkMethod())
    {
        MethodDesc* pOtherMD = pMD->IsReturnDroppingThunk()
            ? pMD->GetAsyncVariantNoCreate()
            : pMD->GetOrdinaryVariantNoCreate();

        // An ordinary variant may be a thunk in a rare case when we start from ReturnDroppingThunk.
        // In such case the regular async variant must not be a thunk.
        if (pOtherMD->IsAsyncThunkMethod())
        {
            pOtherMD = pMD->GetAsyncVariantNoCreate();
            _ASSERTE_MSG(pOtherMD != NULL, "ATSM::TraceManager: Async thunk has no non-thunk variant to step through to");
            _ASSERTE(!pOtherMD->IsAsyncThunkMethod());
        }

        LOG((LF_CORDB, LL_INFO1000, "ATSM::TraceManager: Step through async thunk to target - %p\n", pOtherMD));
        PCODE target = GetStubTarget(pOtherMD);
        if (target == (PCODE)NULL)
        {
            trace->InitForUnjittedMethod(pOtherMD);
            return TRUE;
        }

        trace->InitForManaged(target);
        return TRUE;
    }
    return FALSE;
}
#endif //!DACCESS_COMPILE

#ifdef DACCESS_COMPILE

#ifndef FEATURE_PORTABLE_ENTRYPOINTS
void
PrecodeStubManager::DoEnumMemoryRegions(CLRDataEnumMemoryFlags flags)
{
    SUPPORTS_DAC;
    WRAPPER_NO_CONTRACT;
    DAC_ENUM_VTHIS();
    EMEM_OUT(("MEM: %p PrecodeStubManager\n", dac_cast<TADDR>(this)));
}
#endif // !FEATURE_PORTABLE_ENTRYPOINTS

void
StubLinkStubManager::DoEnumMemoryRegions(CLRDataEnumMemoryFlags flags)
{
    SUPPORTS_DAC;
    WRAPPER_NO_CONTRACT;
    DAC_ENUM_VTHIS();
    EMEM_OUT(("MEM: %p StubLinkStubManager\n", dac_cast<TADDR>(this)));
}

void
RangeSectionStubManager::DoEnumMemoryRegions(CLRDataEnumMemoryFlags flags)
{
    SUPPORTS_DAC;
    WRAPPER_NO_CONTRACT;
    DAC_ENUM_VTHIS();
    EMEM_OUT(("MEM: %p RangeSectionStubManager\n", dac_cast<TADDR>(this)));
}

void
ILStubManager::DoEnumMemoryRegions(CLRDataEnumMemoryFlags flags)
{
    SUPPORTS_DAC;
    WRAPPER_NO_CONTRACT;
    DAC_ENUM_VTHIS();
    EMEM_OUT(("MEM: %p ILStubManager\n", dac_cast<TADDR>(this)));
}

void
PInvokeStubManager::DoEnumMemoryRegions(CLRDataEnumMemoryFlags flags)
{
    SUPPORTS_DAC;
    WRAPPER_NO_CONTRACT;
    DAC_ENUM_VTHIS();
    EMEM_OUT(("MEM: %p PInvokeStubManager\n", dac_cast<TADDR>(this)));
}

#ifdef FEATURE_COMINTEROP
void
CLRToCOMStubManager::DoEnumMemoryRegions(CLRDataEnumMemoryFlags flags)
{
    SUPPORTS_DAC;
    WRAPPER_NO_CONTRACT;
    DAC_ENUM_VTHIS();
    EMEM_OUT(("MEM: %p CLRToCOMStubManager\n", dac_cast<TADDR>(this)));
}
#endif // FEATURE_COMINTEROP

#ifdef FEATURE_VARARGS
void
InteropDispatchStubManager::DoEnumMemoryRegions(CLRDataEnumMemoryFlags flags)
{
    SUPPORTS_DAC;
    WRAPPER_NO_CONTRACT;
    DAC_ENUM_VTHIS();
    EMEM_OUT(("MEM: %p InteropDispatchStubManager\n", dac_cast<TADDR>(this)));
}
#endif // FEATURE_VARARGS

void
VirtualCallStubManager::DoEnumMemoryRegions(CLRDataEnumMemoryFlags flags)
{
    SUPPORTS_DAC;
    WRAPPER_NO_CONTRACT;
    DAC_ENUM_VTHIS();
    EMEM_OUT(("MEM: %p VirtualCallStubManager\n", dac_cast<TADDR>(this)));
#ifdef FEATURE_VIRTUAL_STUB_DISPATCH
    GetCacheEntryRangeList()->EnumMemoryRegions(flags);
#endif // FEATURE_VIRTUAL_STUB_DISPATCH
}

#ifdef TARGET_X86
void TailCallStubManager::DoEnumMemoryRegions(CLRDataEnumMemoryFlags flags)
{
    SUPPORTS_DAC;
    WRAPPER_NO_CONTRACT;
    DAC_ENUM_VTHIS();
    EMEM_OUT(("MEM: %p TailCallStubManager\n", dac_cast<TADDR>(this)));
}
#endif

void AsyncThunkStubManager::DoEnumMemoryRegions(CLRDataEnumMemoryFlags flags)
{
    SUPPORTS_DAC;
    WRAPPER_NO_CONTRACT;
    DAC_ENUM_VTHIS();
    EMEM_OUT(("MEM: %p AsyncThunkStubManager\n", dac_cast<TADDR>(this)));
}

#endif // #ifdef DACCESS_COMPILE
