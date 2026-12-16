// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "stdafx.h"
#include "utilcode.h"

#ifdef HOST_WINDOWS

bool CreateNativeThread(LPTHREAD_START_ROUTINE start, void* arg, size_t stackSize, PCWSTR name, DWORD* pThreadId)
{
    // Create suspended so that the name and the thread id are in place before the thread runs.
    DWORD threadId;
    HANDLE hThread = ::CreateThread(NULL, stackSize, start, arg, CREATE_SUSPENDED | STACK_SIZE_PARAM_IS_A_RESERVATION, &threadId);
    if (hThread == NULL)
    {
        return false;
    }

    if (name != NULL)
    {
        SetThreadName(hThread, name);
    }

    if (pThreadId != NULL)
    {
        *pThreadId = threadId;
    }

    ::ResumeThread(hThread);
    ::CloseHandle(hThread);
    return true;
}

#else // HOST_WINDOWS

#include <pthread.h>
#include <limits.h>
#include <clrconfignocache.h>
#include <minipal/thread.h>
#include <minipal/utf8.h>
#include <minipal/ospagesize.h>

static size_t ReadDefaultNativeThreadStackSize()
{
    size_t stackSize = 0;

    CLRConfigNoCache defStackSize = CLRConfigNoCache::Get("Thread_DefaultStackSize", /*noprefix*/ false, &getenv);
    if (defStackSize.IsSet())
    {
        DWORD size;
        if (defStackSize.TryAsInteger(16, size))
        {
            stackSize = std::max((size_t)size, (size_t)PTHREAD_STACK_MIN);
        }
    }

#if defined(HOST_APPLE) || defined(TARGET_LINUX_MUSL)
    // Match the Windows stack size. On MUSL, the primary thread's stack limit is also moved to this value.
    if (stackSize == 0)
    {
        stackSize = 1536 * 1024;
    }
#endif

    return stackSize;
}

size_t GetDefaultNativeThreadStackSize()
{
    static size_t s_defaultStackSize = ReadDefaultNativeThreadStackSize();
    return s_defaultStackSize;
}

static HRESULT SetPThreadName(pthread_t thread, PCWSTR name)
{
    size_t length = u16_strlen(name) + 1;
    size_t utf8Size = minipal_get_length_utf16_to_utf8((const CHAR16_T*)name, length, 0);
    if (utf8Size == 0)
    {
        return E_INVALIDARG;
    }

    char* utf8Name = (char*)malloc(utf8Size);
    if (utf8Name == NULL)
    {
        return E_OUTOFMEMORY;
    }

    HRESULT hr = S_OK;
    if (minipal_convert_utf16_to_utf8((const CHAR16_T*)name, length, utf8Name, utf8Size, 0) != utf8Size ||
        minipal_set_thread_name(thread, utf8Name) != 0)
    {
        hr = E_FAIL;
    }

    free(utf8Name);
    return hr;
}

HRESULT SetCurrentThreadName(PCWSTR name)
{
    // Don't rename the main thread: that changes the value returned by Process.ProcessName.
    if (minipal_get_current_thread_id() == minipal_get_current_process_id())
    {
        return S_OK;
    }

    return SetPThreadName(pthread_self(), name);
}

HRESULT SetThreadName(HANDLE hThread, PCWSTR name)
{
    pthread_t thread = (pthread_t)hThread;
    if (pthread_equal(thread, pthread_self()))
    {
        return SetCurrentThreadName(name);
    }

    return SetPThreadName(thread, name);
}

bool CreatePThread(void* (*start)(void*), void* arg, size_t stackSize, pthread_t* pThread)
{
    if (stackSize == 0)
    {
        stackSize = GetDefaultNativeThreadStackSize();
    }

    pthread_attr_t attr;
    int error = pthread_attr_init(&attr);
    if (error != 0)
    {
        errno = error;
        return false;
    }

    if (stackSize != 0)
    {
#ifdef PTHREAD_STACK_MIN
        size_t minStackSize = ALIGN_UP(PTHREAD_STACK_MIN, minipal_getpagesize());
#else
        size_t minStackSize = 64 * 1024; // typically accepted by pthread_attr_setstacksize
#endif
        stackSize = std::max(ALIGN_UP(stackSize, minipal_getpagesize()), minStackSize);
        error = pthread_attr_setstacksize(&attr, stackSize);
    }

    if (error == 0)
    {
        error = pthread_attr_setdetachstate(&attr, PTHREAD_CREATE_DETACHED);
    }

    pthread_t thread;
    if (error == 0)
    {
        error = pthread_create(&thread, &attr, start, arg);
    }

    pthread_attr_destroy(&attr);

    if (error != 0)
    {
        errno = error;
        return false;
    }

    if (pThread != NULL)
    {
        *pThread = thread;
    }

    return true;
}

namespace
{
    struct NativeThreadStartInfo
    {
        LPTHREAD_START_ROUTINE start;
        void* arg;
        PCWSTR name;
        DWORD* pThreadId;
        pthread_mutex_t mutex;
        pthread_cond_t cond;
        bool started;
    };

    void* NativeThreadEntry(void* param)
    {
        NativeThreadStartInfo* info = (NativeThreadStartInfo*)param;

        LPTHREAD_START_ROUTINE start = info->start;
        void* arg = info->arg;

        if (info->name != NULL)
        {
            SetCurrentThreadName(info->name);
        }

        if (info->pThreadId != NULL)
        {
            *info->pThreadId = (DWORD)minipal_get_current_thread_id();
        }

        // The creator owns the start info and waits for this signal before returning.
        pthread_mutex_lock(&info->mutex);
        info->started = true;
        pthread_cond_signal(&info->cond);
        pthread_mutex_unlock(&info->mutex);

        start(arg);
        return NULL;
    }
}

bool CreateNativeThread(LPTHREAD_START_ROUTINE start, void* arg, size_t stackSize, PCWSTR name, DWORD* pThreadId)
{
    NativeThreadStartInfo info;
    info.start = start;
    info.arg = arg;
    info.name = name;
    info.pThreadId = pThreadId;
    info.started = false;
    pthread_mutex_init(&info.mutex, NULL);
    pthread_cond_init(&info.cond, NULL);

    bool created = CreatePThread(NativeThreadEntry, &info, stackSize, NULL);
    if (created)
    {
        pthread_mutex_lock(&info.mutex);
        while (!info.started)
        {
            pthread_cond_wait(&info.cond, &info.mutex);
        }
        pthread_mutex_unlock(&info.mutex);
    }

    pthread_cond_destroy(&info.cond);
    pthread_mutex_destroy(&info.mutex);
    return created;
}

#endif // HOST_WINDOWS
