// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include <pal.h>
#include <pal_assert.h>
#include <unistd.h>
#include <errno.h>
#include <signal.h>
#if defined(__linux__)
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

#ifdef __APPLE__
#include <stdlib.h>
#include <string.h>
#include <sys/stat.h>

static const char *s_applicationGroupId;
#endif // __APPLE__

DWORD ProcessDescriptor::InitializeApplicationGroupId()
{
#ifdef __APPLE__
    const char *applicationGroupId = getenv("DOTNET_SANDBOX_APPLICATION_GROUP_ID");
    if (applicationGroupId != nullptr)
    {
        if (strlen(applicationGroupId) > MINIPAL_MAX_APPLICATION_GROUP_ID_LENGTH)
        {
            return ERROR_BAD_LENGTH;
        }

        // "out" is the longest suffix used with this name, so every transport and runtime event pipe name fits.
        char path[MAX_DEBUGGER_TRANSPORT_PIPE_NAME_LENGTH];
        if (!minipal_get_transport_name(path, sizeof(path), "clr-debug-pipe",
                                       minipal_get_current_process_id(), applicationGroupId, "out"))
        {
            return ERROR_FILENAME_EXCED_RANGE;
        }

        // Validate the directory used by the transport, not the sandbox's private temporary directory.
        char *separator = strrchr(path, '/');
        _ASSERTE(separator != nullptr);
        *separator = '\0';
        struct stat info;
        if (stat(path, &info) != 0 || !S_ISDIR(info.st_mode))
        {
            return ERROR_PATH_NOT_FOUND;
        }

        // The string stays valid because the runtime doesn't modify the process environment.
        s_applicationGroupId = applicationGroupId;
    }
#endif // __APPLE__
    return ERROR_SUCCESS;
}

ProcessDescriptor ProcessDescriptor::FromCurrentProcess()
{
#ifdef __APPLE__
    return Create(minipal_get_current_process_id(), s_applicationGroupId);
#else
    return Create(minipal_get_current_process_id(), nullptr);
#endif // __APPLE__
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
    FILE* statFile = fopen(statFileName, "r");
    if (statFile == NULL)
        return false;

    char statLine[4096];
    bool isZombie = false;
    if (fgets(statLine, sizeof(statLine), statFile) != NULL)
    {
        // The comm field is parenthesized and may contain spaces or parentheses; the state follows its last ')'.
        char* commEnd = strrchr(statLine, ')');
        isZombie = commEnd != NULL && commEnd[1] == ' ' && commEnd[2] == 'Z';
    }
    fclose(statFile);
    return isZombie;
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
