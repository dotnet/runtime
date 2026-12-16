// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include <windows.h>

#ifdef HOST_UNIX
#include <dlfcn.h>
#endif

EXTERN_C BOOL WINAPI DllMain2(HANDLE instance, DWORD reason, LPVOID reserved);

// This is a workaround for missing exports on Linux. Defining DllMain forwarder here makes Linux linker export DllMain and other
// methods built under debug/daccess in the final binary.
EXTERN_C
#ifdef HOST_UNIX
DLLEXPORT // Looked up with dlsym by the diagnostic tools that load the DAC (SOS, createdump)
#endif
BOOL WINAPI DllMain(HANDLE instance, DWORD reason, LPVOID reserved)
{
    return DllMain2(instance, reason, reserved);
}

#ifdef HOST_UNIX
// The diagnostic tools that load the DAC call PAL_RegisterModule before DllMain to get
// the instance handle to pass to it, and PAL_UnregisterModule when they are done.
// PAL_RegisterModule returns the base address of the DAC.
EXTERN_C DLLEXPORT HINSTANCE PAL_RegisterModule(LPCSTR lpLibFileName)
{
    Dl_info info;
    if (dladdr((void*)&PAL_RegisterModule, &info) == 0)
    {
        return NULL;
    }
    return (HINSTANCE)info.dli_fbase;
}

EXTERN_C DLLEXPORT VOID PAL_UnregisterModule(HINSTANCE hInstance)
{
}
#endif // HOST_UNIX
