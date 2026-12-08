// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
//

//


#ifndef __CLRHOST_H__
#define __CLRHOST_H__

#include <new>

#include "windows.h" // worth to include before mscoree.h so we are guaranteed to pick few definitions

#include "mscoree.h"
#include "clrinternal.h"
#include "switches.h"
#include "holder.h"
#include "lock.h"
#include "volatile.h"

using std::nothrow;

#include "staticcontract.h"
#include "predeftlsslot.h"
#include "safemath.h"
#include "yieldprocessornormalized.h"

#if !defined(_DEBUG_IMPL) && defined(_DEBUG) && !defined(DACCESS_COMPILE)
#define _DEBUG_IMPL 1
#endif

struct PreserveLastErrorHolder
{
    PreserveLastErrorHolder() noexcept
    {
        m_dwLastError = ::GetLastError();
    }

    ~PreserveLastErrorHolder() noexcept
    {
        ::SetLastError(m_dwLastError);
    }
private:
    DWORD m_dwLastError;
};

//
// TRASH_LASTERROR macro sets bogus last error in debug builds to help find places that fail to save it
//
#ifdef _DEBUG

#define LAST_ERROR_TRASH_VALUE 42424 /* = 0xa5b8 */

#define TRASH_LASTERROR \
    SetLastError(LAST_ERROR_TRASH_VALUE)

#else // _DEBUG

#define TRASH_LASTERROR

#endif // _DEBUG


#ifdef HOST_WINDOWS
HANDLE ClrGetProcessExecutableHeap();
#endif

// Critical section support for CLR DLLs other than the EE.
// Include the header defining each Crst type and its corresponding level (relative rank). This is
// auto-generated from a tool that takes a high-level description of each Crst type and its dependencies.
#include "crsttypes_generated.h"

// For static storage: relies on zero initialization and does not destroy the lock at process exit.
// Satisfies BasicLockable after Initialize, which may be called concurrently with the same type and flags.
class ClrCriticalSectionStatic
{
    friend class ClrCriticalSection;

    void* m_lock;

public:
    ClrCriticalSectionStatic() = default;
    ClrCriticalSectionStatic(const ClrCriticalSectionStatic&) = delete;
    ClrCriticalSectionStatic& operator=(const ClrCriticalSectionStatic&) = delete;

    void Initialize(CrstType type, CrstFlags flags);
    bool IsInitialized() const noexcept { return VolatileLoad(&m_lock) != nullptr; }

    void lock();
    void unlock() noexcept;
};

// An owning critical section. Default-constructed instances must be initialized before use.
// Initialize and the initialized constructor throw an out-of-memory exception if allocation fails.
class ClrCriticalSection final : public ClrCriticalSectionStatic
{
public:
    ClrCriticalSection() noexcept;
    ClrCriticalSection(CrstType type, CrstFlags flags);
    ~ClrCriticalSection();

    ClrCriticalSection(const ClrCriticalSection&) = delete;
    ClrCriticalSection& operator=(const ClrCriticalSection&) = delete;
    ClrCriticalSection(ClrCriticalSection&& other) noexcept;
    ClrCriticalSection& operator=(ClrCriticalSection&&) = delete;
};

using CRITSEC_Holder = std::lock_guard<ClrCriticalSectionStatic>;
using CRITSEC_HolderWithState = std::unique_lock<ClrCriticalSectionStatic>;

#ifndef DACCESS_COMPILE
// Suspend/resume APIs that fail-fast on errors
#ifdef TARGET_WINDOWS
DWORD ClrSuspendThread(HANDLE hThread);
#endif // TARGET_WINDOWS
DWORD ClrResumeThread(HANDLE hThread);
#endif // !DACCESS_COMPILE

DWORD GetClrModulePathName(SString& buffer);

extern thread_local int t_CantAllocCount;

inline void IncCantAllocCount()
{
    t_CantAllocCount++;
}

inline void DecCantAllocCount()
{
    t_CantAllocCount--;
}

class CantAllocHolder
{
public:
    CantAllocHolder ()
    {
        IncCantAllocCount ();
    }
    ~CantAllocHolder()
    {
        DecCantAllocCount ();
    }
};

// At places where want to allocate stress log, we need to first check if we are allowed to do so.
inline bool IsInCantAllocRegion ()
{
    return t_CantAllocCount != 0;
}
inline BOOL IsInCantAllocStressLogRegion()
{
    return t_CantAllocCount != 0;
}

extern thread_local size_t t_CantStopCount;

// For debugging, we can track arbitrary Can't-Stop regions.
// In V1.0, this was on the Thread object, but we need to track this for threads w/o a Thread object.
FORCEINLINE void IncCantStopCount() noexcept
{
    t_CantStopCount++;
}

FORCEINLINE void DecCantStopCount() noexcept
{
    t_CantStopCount--;
}

typedef StateHolder<IncCantStopCount, DecCantStopCount> CantStopHolder;

#ifdef _DEBUG
// For debug-only, this can be used w/ a holder to ensure that we're keeping our CS count balanced.
// We should never use this w/ control flow.
inline size_t GetCantStopCount()
{
    return t_CantStopCount;
}

// At places where we know we're calling out to native code, we can assert that we're NOT in a CS region.
// This is _debug only since we only use it for asserts; not for real code-flow control in a retail build.
inline bool IsInCantStopRegion()
{
    return (GetCantStopCount() > 0);
}
#endif // _DEBUG

#endif
