// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#ifdef HOST_WINDOWS

#include "thread.h"
#include <windows.h>

// Flags of the state returned by minipal_boost_current_thread_priority.
// The low 16 bits of the state hold the priority to restore.
#define MINIPAL_RESTORE_THREAD_PRIORITY 0x10000u
#define MINIPAL_RESTORE_THREAD_BACKGROUND_MODE 0x20000u

size_t minipal_get_current_thread_id(void)
{
    return GetCurrentThreadId();
}

uint32_t minipal_get_current_process_id(void)
{
    return GetCurrentProcessId();
}

uint32_t minipal_boost_current_thread_priority(void)
{
    HANDLE thread = GetCurrentThread();
    int priority = GetThreadPriority(thread);
    if (priority >= THREAD_PRIORITY_NORMAL) // includes THREAD_PRIORITY_ERROR_RETURN
    {
        return 0;
    }

    uint32_t state = 0;

    // A thread in background processing mode reports a priority that SetThreadPriority does not
    // accept, so leave that mode first. This fails if the thread is not in that mode.
    if (SetThreadPriority(thread, THREAD_MODE_BACKGROUND_END))
    {
        state = MINIPAL_RESTORE_THREAD_BACKGROUND_MODE;
        priority = GetThreadPriority(thread);
    }

    // Change the priority only if it can be set back. A process in background processing mode reports
    // priorities that cannot.
    if (priority < THREAD_PRIORITY_NORMAL
        && SetThreadPriority(thread, priority)
        && SetThreadPriority(thread, THREAD_PRIORITY_NORMAL))
    {
        state |= MINIPAL_RESTORE_THREAD_PRIORITY | (uint16_t)priority;
    }

    return state;
}

void minipal_restore_current_thread_priority(uint32_t state)
{
    HANDLE thread = GetCurrentThread();

    // Restore the priority before reentering background processing mode, which returns to it on exit.
    // A priority other than normal means that someone else has changed it in the meantime.
    if ((state & MINIPAL_RESTORE_THREAD_PRIORITY) != 0 && GetThreadPriority(thread) == THREAD_PRIORITY_NORMAL)
    {
        SetThreadPriority(thread, (int16_t)state);
    }

    if ((state & MINIPAL_RESTORE_THREAD_BACKGROUND_MODE) != 0)
    {
        SetThreadPriority(thread, THREAD_MODE_BACKGROUND_BEGIN);
    }
}

#else // HOST_WINDOWS

#if defined(__linux__) && !defined(_GNU_SOURCE)
// glibc declares pthread_setname_np only when _GNU_SOURCE is defined before <pthread.h>.
#define _GNU_SOURCE
#elif defined(__APPLE__) && !defined(_DARWIN_C_SOURCE)
// pthread_threadid_np and pthread_setname_np are hidden by _XOPEN_SOURCE unless
// _DARWIN_C_SOURCE is defined before <pthread.h>.
#define _DARWIN_C_SOURCE
#endif

#include "minipalconfig.h"
#include "thread.h"

#include <stdint.h>
#include <stdlib.h>
#include <string.h>
#include <unistd.h>

#if defined(__linux__)
#include <sys/syscall.h>
#include <unistd.h>
#elif defined(__FreeBSD__)
#include <pthread_np.h>
#elif defined(__OpenBSD__)
#include <pthread_np.h>
#include <unistd.h>
#elif defined(__NetBSD__)
#include <lwp.h>
#elif defined(__HAIKU__)
#include <kernel/OS.h>
#endif

#if defined(__EMSCRIPTEN__)
#include <emscripten/stack.h>
#elif defined(__wasi__)
// Linker-defined bounds of the stack.
extern char __stack_low;
extern char __stack_high;
#endif

#ifdef PTHREAD_MAX_NAMELEN_NP
#define MINIPAL_MAX_THREAD_NAME_LENGTH (PTHREAD_MAX_NAMELEN_NP - 1)
#elif defined(__APPLE__)
#define MINIPAL_MAX_THREAD_NAME_LENGTH 63
#elif defined(__FreeBSD__)
#define MINIPAL_MAX_THREAD_NAME_LENGTH MAXCOMLEN
#elif defined(__HAIKU__)
#define MINIPAL_MAX_THREAD_NAME_LENGTH (B_OS_NAME_LENGTH - 1)
#else
#define MINIPAL_MAX_THREAD_NAME_LENGTH 15
#endif

#if !defined(__wasm) || defined(_REENTRANT)
PLATFORM_THREAD_LOCAL size_t minipal_cached_thread_id;
#endif

uint32_t minipal_get_current_process_id(void)
{
#ifdef __wasi__
    // WASI has no process IDs. Return the same placeholder as wasi-libc's emulated getpid() and
    // the managed Environment.ProcessId on WASI (see Environment.Browser.cs), so they agree.
    return 42;
#else
    return (uint32_t)getpid();
#endif
}

uint32_t minipal_boost_current_thread_priority(void)
{
    return 0;
}

void minipal_restore_current_thread_priority(uint32_t state)
{
    (void)state;
}

size_t minipal_get_current_thread_id_no_cache(void)
{
    size_t tid;
#if defined(__wasm) && !defined(_REENTRANT)
    tid = 1; // In non-reentrant WASM builds, we define a single thread with ID 1.
#else // !__wasm || _REENTRANT

#if defined(__linux__)
    tid = (size_t)syscall(SYS_gettid);
#elif defined(__APPLE__)
    uint64_t thread_id;
    pthread_threadid_np(pthread_self(), &thread_id);
    tid = (size_t)thread_id;  // Cast the uint64_t thread ID to size_t
#elif defined(__FreeBSD__)
    tid = (size_t)pthread_getthreadid_np();
#elif defined(__NetBSD__)
    tid = (size_t)_lwp_self();
#elif defined(__OpenBSD__)
    tid = (size_t)getthrid();
#elif defined(__HAIKU__)
    tid = (size_t)find_thread(NULL);
#elif defined(__sun)
    tid = (size_t)pthread_self();
#elif defined(__wasm)
    tid = (size_t)(void*)pthread_self();
#else
#error "Unsupported platform"
#endif

#endif // __wasm && !_REENTRANT
    return tid;
}

extern size_t minipal_get_current_thread_id(void);

bool minipal_get_current_thread_stack_bounds(void** low, void** high)
{
#if defined(__APPLE__)
    pthread_t thread = pthread_self();
    *high = pthread_get_stackaddr_np(thread);
    *low = (uint8_t*)*high - pthread_get_stacksize_np(thread);
    return true;
#elif defined(__OpenBSD__)
    // ss_sp is the highest address of the stack.
    stack_t stack;
    if (pthread_stackseg_np(pthread_self(), &stack) != 0)
    {
        return false;
    }

    *high = stack.ss_sp;
    *low = (uint8_t*)stack.ss_sp - stack.ss_size;
    return true;
#elif defined(__EMSCRIPTEN__)
    uintptr_t end = emscripten_stack_get_end();
    *high = (void*)emscripten_stack_get_base();
    if (end == 0)
    {
        // The runtime doesn't accept a zero stack limit. When the stack ends at 0, Emscripten uses
        // [0, 4) for its null-write sentinel and [4, 12) for its stack cookies, so leave Emscripten's
        // limits unchanged and report an aligned limit above those bytes instead.
        end = 16;
    }

    *low = (void*)end;
    return true;
#elif defined(__wasi__)
    *high = &__stack_high;
    // The stack can start at address zero, which the runtime doesn't accept as a limit.
    // Read the address through a volatile so the compiler can't assume it's non-null.
    char* volatile stackLow = &__stack_low;
    *low = (stackLow != NULL) ? (void*)stackLow : (void*)sizeof(size_t);
    return true;
#else
    pthread_attr_t attr;
    size_t size;
    void* addr;

    if (pthread_attr_init(&attr) != 0)
    {
        return false;
    }

#if HAVE_PTHREAD_ATTR_GET_NP
    int status = pthread_attr_get_np(pthread_self(), &attr);
#elif HAVE_PTHREAD_GETATTR_NP
    int status = pthread_getattr_np(pthread_self(), &attr);
#else
#error "Don't know how to get thread attributes on this platform"
#endif
    if (status == 0)
    {
        status = pthread_attr_getstack(&attr, &addr, &size);
    }

    pthread_attr_destroy(&attr);
    if (status != 0)
    {
        return false;
    }

    *low = addr;
    *high = (uint8_t*)addr + size;
    return true;
#endif
}

int minipal_set_thread_name(pthread_t thread, const char* name)
{
#ifdef __wasm
    // WASM does not support pthread_setname_np yet: https://github.com/emscripten-core/emscripten/pull/18751
    return 0;
#else
    const char* threadName = name;
    char truncatedName[MINIPAL_MAX_THREAD_NAME_LENGTH + 1];

    if (strlen(name) > MINIPAL_MAX_THREAD_NAME_LENGTH)
    {
        strncpy(truncatedName, name, MINIPAL_MAX_THREAD_NAME_LENGTH);
        truncatedName[MINIPAL_MAX_THREAD_NAME_LENGTH] = '\0';
        threadName = truncatedName;
    }

#if defined(__APPLE__)
    // On Apple OSes, pthread_setname_np only works for the calling thread.
    if (thread != pthread_self()) return 0;

    return pthread_setname_np(threadName);
#elif defined(__OpenBSD__)
    pthread_set_name_np(thread, threadName);
    return 0;
#elif defined(__HAIKU__)
    return rename_thread(get_pthread_thread_id(thread), threadName);
#else
    return pthread_setname_np(thread, threadName);
#endif
#endif
}

#endif // HOST_WINDOWS
