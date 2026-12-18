// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include <pal.h>
#include <pal_assert.h>
#include <unistd.h>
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

void GetTransportPipeName(
    char *name,
    DWORD id,
    const char *applicationGroupId,
    const char *suffix)
{
    minipal_get_transport_name(
        name,
        MAX_DEBUGGER_TRANSPORT_PIPE_NAME_LENGTH,
        "clr-debug-pipe",
        id,
        applicationGroupId,
        suffix);
}
