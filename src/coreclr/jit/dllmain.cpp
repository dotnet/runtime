// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "jitpch.h"
#ifdef _MSC_VER
#pragma hdrstop
#endif
#include "emit.h"
#include "corexcep.h"

#ifndef DLLEXPORT
#define DLLEXPORT
#endif // !DLLEXPORT

extern void jitShutdown(bool processIsTerminating);

#if defined(HOST_ARM64) && defined(HOST_UNIX)
// Read by the Interlocked* functions in pal.h. The JIT doesn't use LSE atomics. This file is
// only in the shared library, because the VM's PAL defines it for the static JIT.
bool g_arm64_atomics_present = false;
#endif

#ifdef HOST_WINDOWS
/*****************************************************************************/
// Only Windows calls this. On Unix, it isn't exported, so nothing can call it.
extern "C" DLLEXPORT BOOL WINAPI DllMain(HANDLE hInstance, DWORD dwReason, LPVOID pvReserved)
{
    if (dwReason == DLL_PROCESS_ATTACH)
    {
        DisableThreadLibraryCalls((HINSTANCE)hInstance);
    }
    else if (dwReason == DLL_PROCESS_DETACH)
    {
        // From MSDN: If fdwReason is DLL_PROCESS_DETACH, lpvReserved is NULL if FreeLibrary has
        // been called or the DLL load failed and non-NULL if the process is terminating.
        bool processIsTerminating = (pvReserved != nullptr);
        jitShutdown(processIsTerminating);
    }

    return TRUE;
}
#endif // HOST_WINDOWS
