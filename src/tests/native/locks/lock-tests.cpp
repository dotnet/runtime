// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "lock.h"
#include <cstdio>
#include <thread>

static bool CanAcquireOnOtherThread(std::mutex& mutex)
{
    bool acquired = false;
    std::thread thread([&]()
    {
        acquired = mutex.try_lock();
        if (acquired)
            mutex.unlock();
    });
    thread.join();
    return acquired;
}

int main()
{
    std::mutex mutex;
    std::unique_lock<std::mutex> owner(mutex);
    InverseLock<std::mutex> inverse(&mutex);

    {
        std::lock_guard<InverseLock<std::mutex>> guard(inverse);
        if (!CanAcquireOnOtherThread(mutex))
        {
            std::fprintf(stderr, "Inverse lock did not release the mutex.\n");
            return 1;
        }
    }
    if (CanAcquireOnOtherThread(mutex))
    {
        std::fprintf(stderr, "Inverse lock did not reacquire the mutex.\n");
        return 2;
    }

    try
    {
        std::lock_guard<InverseLock<std::mutex>> guard(inverse);
        throw 42;
    }
    catch (int value)
    {
        if (value != 42 || CanAcquireOnOtherThread(mutex))
        {
            std::fprintf(stderr, "Exception unwinding did not reacquire the mutex.\n");
            return 3;
        }
    }

    {
        std::unique_lock<InverseLock<std::mutex>> guard(inverse);
        guard.release();
        owner.release();
    }
    if (!CanAcquireOnOtherThread(mutex))
    {
        std::fprintf(stderr, "Suppressed reacquisition unexpectedly locked the mutex.\n");
        return 4;
    }

    InverseLock<std::mutex> nullInverse(nullptr);
    std::lock_guard<InverseLock<std::mutex>> nullGuard(nullInverse);
    std::puts("Inverse lock scope, unwinding, suppression, and null ownership passed.");
    return 0;
}
