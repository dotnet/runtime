// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#ifndef CLR_LOCK_H
#define CLR_LOCK_H

#include "staticcontract.h"
#include <mutex>

// The underlying lock must already be held when this view is locked.
template <typename Mutex>
class InverseLock
{
    Mutex* const m_mutex;

public:
    explicit InverseLock(Mutex* mutex) : m_mutex(mutex) { }

    void lock()
    {
        STATIC_CONTRACT_WRAPPER;
        if (m_mutex != nullptr)
            m_mutex->unlock();
    }

    void unlock() noexcept
    {
        STATIC_CONTRACT_WRAPPER;
        if (m_mutex != nullptr)
            m_mutex->lock();
    }
};

#endif // CLR_LOCK_H
