// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
//

#include "common.h"
#include <minipal/time.h>

#include "mscoree.h"
#include "corhost.h"
#include "threads.h"

// Locking routines supplied by the EE to the other DLLs of the CLR.
ClrCriticalSection::ClrCriticalSection(CrstType crstType, CrstFlags flags)
    : ClrCriticalSection()
{
    Initialize(crstType, flags);
}

ClrCriticalSection::ClrCriticalSection() noexcept
    : ClrCriticalSectionStatic()
{
}

ClrCriticalSection::ClrCriticalSection(ClrCriticalSection&& other) noexcept
{
    m_lock = other.m_lock;
    other.m_lock = nullptr;
}

void ClrCriticalSectionStatic::Initialize(CrstType crstType, CrstFlags flags)
{
    CONTRACTL
    {
        THROWS;
        GC_NOTRIGGER;
    }
    CONTRACTL_END;

    if (IsInitialized())
        return;

    Crst* lock = new Crst(crstType, flags);
    if (InterlockedCompareExchangeT(&m_lock, static_cast<void*>(lock), nullptr) != nullptr)
        delete lock;
}

ClrCriticalSection::~ClrCriticalSection()
{
    CONTRACTL
    {
        NOTHROW;
        WRAPPER(GC_NOTRIGGER);
    }
    CONTRACTL_END;

    delete static_cast<Crst*>(m_lock);
}

DEBUG_NOINLINE void ClrCriticalSectionStatic::lock()
{
    _ASSERTE(IsInitialized());
    // Entering a critical section has many different contracts
    // depending on the flags used to initialize the critical section.
    // See CrstBase::Enter() for the actual contract. It's much too
    // complex to repeat here.

    CONTRACTL
    {
        WRAPPER(THROWS);
        WRAPPER(GC_TRIGGERS);
    }
    CONTRACTL_END;

    static_cast<Crst*>(m_lock)->Enter();
}

DEBUG_NOINLINE void ClrCriticalSectionStatic::unlock() noexcept
{
    _ASSERTE(IsInitialized());
    CONTRACTL
    {
        NOTHROW;
        GC_NOTRIGGER;
    }
    CONTRACTL_END;

    static_cast<Crst*>(m_lock)->Leave();
}

#ifndef DACCESS_COMPILE

NOINLINE static void FailFastOnApiErrorWithHandle(const CHAR *apiName, HANDLE handle)
{
    WRAPPER_NO_CONTRACT;

    DWORD errorCode = GetLastError();
    CHAR messageUtf8[128] = "\0";
    sprintf_s(
        messageUtf8,
        ARRAY_SIZE(messageUtf8),
        "%s failed with error %u. Handle: 0x%p",
        apiName,
        errorCode,
        (void*)handle);

    MAKE_WIDEPTR_FROMUTF8_NOTHROW(message, messageUtf8);
    EEPOLICY_HANDLE_FATAL_ERROR_WITH_MESSAGE(COR_E_EXECUTIONENGINE, message);
}

#ifdef TARGET_WINDOWS
DWORD ClrSuspendThread(HANDLE hThread)
{
    WRAPPER_NO_CONTRACT;

    DWORD result = SuspendThread(hThread);
    if (result == (DWORD)-1)
    {
        FailFastOnApiErrorWithHandle("SuspendThread", hThread);
    }

    return result;
}
#endif // TARGET_WINDOWS

DWORD ClrResumeThread(HANDLE hThread)
{
    WRAPPER_NO_CONTRACT;

    DWORD result = ResumeThread(hThread);
    if (result == (DWORD)-1)
    {
        FailFastOnApiErrorWithHandle("ResumeThread", hThread);
    }

    return result;
}

#endif // !DACCESS_COMPILE
