// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "stdafx.h"

#include <minipal/mutex.h>
#include <minipal.h>

#include "mscoree.h"
#include "clrinternal.h"
#include "clrhost.h"
#include "ex.h"

thread_local size_t t_ThreadType;

ClrCriticalSection::ClrCriticalSection() noexcept
    : ClrCriticalSectionStatic()
{
}

ClrCriticalSection::ClrCriticalSection(CrstType crstType, CrstFlags flags)
    : ClrCriticalSection()
{
    Initialize(crstType, flags);
}

ClrCriticalSection::ClrCriticalSection(ClrCriticalSection&& other) noexcept
{
    m_lock = other.m_lock;
    other.m_lock = nullptr;
}

void ClrCriticalSectionStatic::Initialize(CrstType crstType, CrstFlags flags)
{
    if (IsInitialized())
        return;

    minipal_mutex* mt = (minipal_mutex*)malloc(sizeof(minipal_mutex));
    if (mt == nullptr)
    {
        ThrowOutOfMemory();
    }

    minipal_mutex_init(mt);
    if (InterlockedCompareExchangeT(&m_lock, static_cast<void*>(mt), nullptr) != nullptr)
    {
        minipal_mutex_destroy(mt);
        free(mt);
    }
}

ClrCriticalSection::~ClrCriticalSection()
{
    if (m_lock != nullptr)
    {
        minipal_mutex_destroy((minipal_mutex*)m_lock);
        free(m_lock);
    }
}

void ClrCriticalSectionStatic::lock()
{
    _ASSERTE(IsInitialized());
    minipal_mutex_enter((minipal_mutex*)m_lock);
}

void ClrCriticalSectionStatic::unlock() noexcept
{
    _ASSERTE(IsInitialized());
    minipal_mutex_leave((minipal_mutex*)m_lock);
}

//------------------------------------------------------------------------------
// Helper function to get an exception from outside the exception.  In
//  the CLR, it may be from the Thread object.  Non-CLR users have no thread object,
//  and it will do nothing.

void GetLastThrownObjectExceptionFromThread(Exception** ppException)
{
    *ppException = NULL;
}

#ifdef HOST_WINDOWS
void CreateCrashDumpIfEnabled(bool stackoverflow)
{
}
#endif
