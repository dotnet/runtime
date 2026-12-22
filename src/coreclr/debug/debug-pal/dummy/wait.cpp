// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include <errno.h>
#include <new>
#include "debugwait.h"

namespace
{
struct Waitable
{
    unsigned references = 1;
    bool signaled;
    bool autoReset;
};
}

WaitHandle::WaitHandle(void* handle) : m_handle(handle)
{
}

WaitHandle::WaitHandle(const WaitHandle& handle) : m_handle(handle.m_handle)
{
    if (IsValid())
        ++static_cast<Waitable*>(m_handle)->references;
}

WaitHandle::~WaitHandle()
{
    Waitable* waitable = static_cast<Waitable*>(m_handle);
    if (waitable != nullptr && --waitable->references == 0)
        delete waitable;
}

WaitEvent::WaitEvent(bool initialState) : WaitHandle(new (std::nothrow) Waitable{1, initialState, true})
{
}

bool WaitEvent::Set()
{
    if (!IsValid())
        return false;
    static_cast<Waitable*>(GetWaitable())->signaled = true;
    return true;
}

bool WaitEvent::Reset()
{
    if (!IsValid())
        return false;
    static_cast<Waitable*>(GetWaitable())->signaled = false;
    return true;
}

WaitLatch::WaitLatch() : WaitHandle(new (std::nothrow) Waitable{1, false, false})
{
}

bool WaitLatch::Set()
{
    if (!IsValid())
        return false;
    static_cast<Waitable*>(GetWaitable())->signaled = true;
    return true;
}

int32_t WaitHandle::Wait(const WaitHandle* const* handles, uint32_t count, uint32_t timeout)
{
    if (handles == nullptr || count == 0 || count > 64)
    {
        errno = EINVAL;
        return Failed;
    }

    for (uint32_t index = 0; index < count; index++)
    {
        if (handles[index] == nullptr || !handles[index]->IsValid())
        {
            errno = EINVAL;
            return Failed;
        }
    }

    for (uint32_t index = 0; index < count; index++)
    {
        Waitable* waitable = static_cast<Waitable*>(handles[index]->m_handle);
        if (waitable->signaled)
        {
            if (waitable->autoReset)
                waitable->signaled = false;
            return static_cast<int32_t>(index);
        }
    }

    // Nothing can signal an event while the browser's only thread is blocked.
    if (timeout != 0)
    {
        errno = ENOTSUP;
        return Failed;
    }
    return Timeout;
}
