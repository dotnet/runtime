// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include <pal.h>
#include <unistd.h>
#include <errno.h>
#include <signal.h>
#if defined(__linux__)
#include <fcntl.h>
#include <stdio.h>
#include <string.h>
#elif defined(__APPLE__) || defined(__FreeBSD__)
#include <sys/proc.h>
#include <sys/types.h>
#include <sys/sysctl.h>
#if defined(__FreeBSD__)
#include <sys/user.h>
#endif // __FreeBSD__
#endif // __linux__
#include <minipal/thread.h>
#include <minipal/transportname.h>
#include "processdescriptor.h"

ProcessDescriptor ProcessDescriptor::FromCurrentProcess()
{
    return Create(minipal_get_current_process_id(), nullptr);
}

bool GetTransportPipeName(
    char *name,
    DWORD id,
    const char *applicationGroupId,
    const char *suffix)
{
    return minipal_get_transport_name(
        name,
        MAX_DEBUGGER_TRANSPORT_PIPE_NAME_LENGTH,
        "clr-debug-pipe",
        id,
        applicationGroupId,
        suffix);
}

#ifndef TARGET_WASI
static bool IsTransportTargetZombie(DWORD pid)
{
#if defined(__linux__)
    char statFileName[64];
    snprintf(statFileName, sizeof(statFileName), "/proc/%u/stat", pid);
    int statFile = open(statFileName, O_RDONLY | O_CLOEXEC);
    if (statFile == -1)
        return false;

    // Read the whole record: the comm field can contain any character, including newlines.
    char statRecord[4096];
    size_t length = 0;
    ssize_t bytesRead;
    while (length < sizeof(statRecord) - 1 &&
           ((bytesRead = read(statFile, statRecord + length, sizeof(statRecord) - 1 - length)) > 0 ||
            (bytesRead == -1 && errno == EINTR)))
    {
        if (bytesRead > 0)
            length += (size_t)bytesRead;
    }
    close(statFile);
    statRecord[length] = '\0';

    // The state and the thread count follow the last ')', which closes the comm field. The leader is a
    // zombie as soon as the main thread calls pthread_exit(), even though other threads keep running; the
    // process has only exited once the leader is the last thread left.
    char* commEnd = strrchr(statRecord, ')');
    char state;
    long threadCount;
    return commEnd != NULL &&
        sscanf(commEnd + 1, " %c %*d %*d %*d %*d %*d %*u %*u %*u %*u %*u %*u %*u %*d %*d %*d %*d %ld",
            &state, &threadCount) == 2 &&
        state == 'Z' && threadCount == 1;
#elif defined(__APPLE__) || defined(__FreeBSD__)
    struct kinfo_proc info = {};
    size_t size = sizeof(info);
    int mib[4] = { CTL_KERN, KERN_PROC, KERN_PROC_PID, (int)pid };
    if (sysctl(mib, sizeof(mib) / sizeof(*mib), &info, &size, nullptr, 0) != 0)
        return false;

#if defined(__APPLE__)
    return info.kp_proc.p_stat == SZOMB;
#else // __FreeBSD__
    return info.ki_stat == SZOMB;
#endif
#else
    (void)pid;
    return false;
#endif
}
#endif // !TARGET_WASI

bool HasTransportTargetExited(DWORD pid)
{
#ifdef TARGET_WASI
    (void)pid;
    return false;
#else
    if (pid == ProcessDescriptor::UNINITIALIZED_PID)
        return false;

    int result;
    do
    {
        result = kill(pid, 0);
    } while (result == -1 && errno == EINTR);
    return (result == -1 && errno == ESRCH) || IsTransportTargetZombie(pid);
#endif // TARGET_WASI
}
