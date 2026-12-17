// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if !GEN_PINVOKE
#include <minipal/entrypoints.h>
#include <emscripten.h>

#ifndef EXTERN_C
#define EXTERN_C extern
#endif//EXTERN_C

// implemented in JavaScript
EXTERN_C void* SystemInteropJS_BindJSImportST(void* signature);
EXTERN_C void SystemInteropJS_InvokeJSImportST(int32_t functionHandle, void *args);
EXTERN_C void SystemInteropJS_ReleaseCSOwnedObject (intptr_t jsHandle, int32_t handoffs);
EXTERN_C void SystemInteropJS_ResolveOrRejectPromise (void *args);
EXTERN_C void SystemInteropJS_CancelPromise (intptr_t taskHolderGCHandle);
EXTERN_C void SystemInteropJS_InvokeJSFunction (intptr_t functionJSSHandle, void *args);
#ifdef __EMSCRIPTEN_PTHREADS__
// implemented in interop_mailbox.c
EXTERN_C int32_t SystemInteropJS_GetThreadBlockingMode (void);
EXTERN_C int32_t SystemInteropJS_DispatchToRealm (int32_t mailbox, int32_t op, int32_t arg0, int32_t arg1);
EXTERN_C void SystemInteropJS_PostToRealm (int32_t mailbox, int32_t op, int32_t arg0, int32_t arg1);
EXTERN_C int32_t SystemInteropJS_GetUIMailbox (void);
EXTERN_C int32_t SystemInteropJS_GetCurrentMailbox (void);
EXTERN_C int32_t SystemInteropJS_CreateRealm (int32_t managedMailbox);
EXTERN_C void SystemInteropJS_RunDispatcher (void);
#endif

static const Entry s_browserNative[] =
{
    DllImportEntry(SystemInteropJS_BindJSImportST)
    DllImportEntry(SystemInteropJS_InvokeJSImportST)
    DllImportEntry(SystemInteropJS_ReleaseCSOwnedObject)
    DllImportEntry(SystemInteropJS_ResolveOrRejectPromise)
    DllImportEntry(SystemInteropJS_CancelPromise)
    DllImportEntry(SystemInteropJS_InvokeJSFunction)
#ifdef __EMSCRIPTEN_PTHREADS__
    DllImportEntry(SystemInteropJS_GetThreadBlockingMode)
    DllImportEntry(SystemInteropJS_DispatchToRealm)
    DllImportEntry(SystemInteropJS_PostToRealm)
    DllImportEntry(SystemInteropJS_GetUIMailbox)
    DllImportEntry(SystemInteropJS_GetCurrentMailbox)
    DllImportEntry(SystemInteropJS_CreateRealm)
    DllImportEntry(SystemInteropJS_RunDispatcher)
#endif
};

EXTERN_C const void* SystemJSInteropResolveDllImport(const char* name);

EXTERN_C const void* SystemJSInteropResolveDllImport(const char* name)
{
    return minipal_resolve_dllimport(s_browserNative, ARRAY_SIZE(s_browserNative), name);
}
#endif // not GEN_PINVOKE
