// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

/*++
Module Name:
    module.cpp

Abstract:
    Implementation of the loader functions on top of dlopen. An HMODULE returned by
    LoadLibraryExW is the dlopen handle.
--*/

#include "pal/dbgmsg.h"
SET_DEFAULT_DEBUG_CHANNEL(LOADER); // some headers have code with asserts, so do this first

#include "pal/palinternal.h"
#include <minipal/utf8.h>
#include <minipal/getexepath.h>

#include <errno.h>
#include <string.h>
#include <dlfcn.h>
#include <stdlib.h>

#if defined(TARGET_WASI)
#include "pal/wasi/pal_wasi_missing.h"
#endif

/*++
Function:
  LoadLibraryExW

See MSDN doc. dwFlags must be 0.
--*/
HMODULE
PALAPI
LoadLibraryExW(
    IN LPCWSTR lpLibFileName,
    IN /*Reserved*/ HANDLE hFile,
    IN DWORD dwFlags)
{
    if (dwFlags != 0)
    {
        ASSERT("LoadLibraryExW flags are not supported\n");
        SetLastError(ERROR_INVALID_PARAMETER);
        return nullptr;
    }

    if (lpLibFileName == nullptr || lpLibFileName[0] == W('\0'))
    {
        SetLastError(ERROR_MOD_NOT_FOUND);
        return nullptr;
    }

    size_t length = minipal_u16_strlen((const CHAR16_T*)lpLibFileName) + 1;
    size_t utf8Length = minipal_get_length_utf16_to_utf8((const CHAR16_T*)lpLibFileName, length, 0);
    char* utf8Name = utf8Length != 0 ? (char*)malloc(utf8Length) : nullptr;
    if (utf8Name == nullptr ||
        minipal_convert_utf16_to_utf8((const CHAR16_T*)lpLibFileName, length, utf8Name, utf8Length, 0) == 0)
    {
        free(utf8Name);
        SetLastError(ERROR_INVALID_PARAMETER);
        return nullptr;
    }

    HMODULE hModule = (HMODULE)dlopen(utf8Name, RTLD_LAZY);
    free(utf8Name);

    if (hModule == nullptr)
    {
        SetLastError(ERROR_MOD_NOT_FOUND);
    }

    return hModule;
}

/*++
Function:
  GetProcAddress

See MSDN doc.
--*/
FARPROC
PALAPI
GetProcAddress(
    IN HMODULE hModule,
    IN LPCSTR lpProcName)
{
    if (hModule == nullptr || lpProcName == nullptr || *lpProcName == '\0')
    {
        SetLastError(ERROR_INVALID_PARAMETER);
        return nullptr;
    }

    FARPROC procAddress = (FARPROC)dlsym(hModule, lpProcName);
    if (procAddress == nullptr)
    {
        SetLastError(ERROR_PROC_NOT_FOUND);
    }

    return procAddress;
}

/*++
Function:
  FreeLibrary

See MSDN doc.
--*/
BOOL
PALAPI
FreeLibrary(
    IN OUT HMODULE hLibModule)
{
    if (hLibModule == nullptr || dlclose(hLibModule) != 0)
    {
        SetLastError(ERROR_INVALID_HANDLE);
        return FALSE;
    }

    return TRUE;
}

/*++
Function:
  GetModuleFileNameW

See MSDN doc. hModule is NULL for the executable, or an address inside the module,
such as its base address. It can't be a handle returned by LoadLibraryExW.
--*/
DWORD
PALAPI
GetModuleFileNameW(
    IN HMODULE hModule,
    OUT LPWSTR lpFileName,
    IN DWORD nSize)
{
    char* exePath = nullptr;
    const char* path;
    if (hModule == nullptr)
    {
        exePath = minipal_getexepath();
        path = exePath;
    }
    else
    {
        Dl_info info;
        path = (dladdr(hModule, &info) != 0) ? info.dli_fname : nullptr;
    }

    if (path == nullptr)
    {
        SetLastError(ERROR_INVALID_HANDLE);
        return 0;
    }

    size_t length = strlen(path) + 1;
    size_t utf16Length = minipal_get_length_utf8_to_utf16(path, length, 0);
    DWORD result = 0;
    if (utf16Length > nSize)
    {
        // Like Windows, return nSize when the buffer is too small.
        SetLastError(ERROR_INSUFFICIENT_BUFFER);
        result = nSize;
    }
    else if (minipal_convert_utf8_to_utf16(path, length, (CHAR16_T*)lpFileName, nSize, 0) == 0)
    {
        SetLastError(ERROR_INVALID_PARAMETER);
    }
    else
    {
        // The returned length doesn't include the terminating null.
        result = (DWORD)(utf16Length - 1);
    }

    free(exePath);
    return result;
}

/*++
Function:
  PAL_RegisterModule

  Kept for the diagnostic tools that load the DAC and call its DllMain. Returns the
  base address of the module that contains this function.
--*/
HINSTANCE
PALAPI
PAL_RegisterModule(
    IN LPCSTR lpLibFileName)
{
    Dl_info info;
    if (dladdr((void*)&PAL_RegisterModule, &info) == 0)
    {
        SetLastError(ERROR_MOD_NOT_FOUND);
        return nullptr;
    }

    return (HINSTANCE)info.dli_fbase;
}

/*++
Function:
  PAL_UnregisterModule

  Counterpart of PAL_RegisterModule. Does nothing.
--*/
VOID
PALAPI
PAL_UnregisterModule(
    IN HINSTANCE hInstance)
{
}
