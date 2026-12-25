// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "minipalconfig.h"

#if HAVE_RESOURCE_H
#include <sys/resource.h>
#endif

#ifdef __APPLE__
#include <sys/sysctl.h>
#endif

#include "descriptorlimit.h"

bool minipal_increase_descriptor_limit(void)
{
#ifdef __wasm__
    // WebAssembly cannot set limits
#elif TARGET_LINUX_MUSL
    // Setting RLIMIT_NOFILE breaks debugging of coreclr on Alpine Linux for some reason
#elif HAVE_RESOURCE_H
    struct rlimit rlp;
    int result;

    result = getrlimit(RLIMIT_NOFILE, &rlp);
    if (result != 0)
    {
        return false;
    }
#ifdef __APPLE__
    // The kernel doesn't give a process more than kern.maxfilesperproc descriptors, whatever the
    // hard limit says (usually RLIM_INFINITY). Going above it only makes sysconf(_SC_OPEN_MAX)
    // report the bigger value, and child processes inherit it.
    int maxFilesPerProc;
    size_t size = sizeof(maxFilesPerProc);
    result = sysctlbyname("kern.maxfilesperproc", &maxFilesPerProc, &size, NULL, 0);
    if (result != 0)
    {
        return false;
    }

    rlim_t limit = rlp.rlim_max;
    if (limit > (rlim_t)maxFilesPerProc)
    {
        limit = (rlim_t)maxFilesPerProc;
    }

    // Don't lower a soft limit that is already higher, e.g. one set with ulimit -n.
    if (rlp.rlim_cur >= limit)
    {
        return true;
    }

    rlp.rlim_cur = limit;
#else
    // Set our soft limit for file descriptors to be the same
    // as the max limit.
    rlp.rlim_cur = rlp.rlim_max;
#endif
    result = setrlimit(RLIMIT_NOFILE, &rlp);
    if (result != 0)
    {
        return false;
    }
#endif
    return true;
}
