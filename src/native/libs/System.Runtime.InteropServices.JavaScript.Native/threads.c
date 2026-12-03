// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include <stdint.h>
#include <stdlib.h>
#include <emscripten.h>

#ifdef __EMSCRIPTEN_PTHREADS__
#include <pthread.h>
#include <emscripten/eventloop.h>
#include <emscripten/proxying.h>

extern void SystemInteropJS_GetManagedStackTrace(void* args);
extern void SystemInteropJS_CallDelegate(void* args);
extern void SystemInteropJS_CompleteTask(void* args);
extern void SystemInteropJS_ReleaseJSOwnedObjectByGCHandle(void* args);
extern void SystemInteropJS_BindAssemblyExports(void* args);
extern void SystemInteropJS_CallJSExport(int32_t methodHandle, void* args);

typedef void (*js_export_hook)(void* args);
typedef void (*synchronization_context_pump)(void);

static js_export_hook s_beforeSyncJSExport;
static js_export_hook s_afterSyncJSExport;
static synchronization_context_pump s_pump;

typedef struct
{
    int32_t exportIndex;
    int32_t methodHandle;
    void* args;
} export_call;

static void invoke_export(const export_call* call)
{
    switch (call->exportIndex)
    {
        case 0: SystemInteropJS_GetManagedStackTrace(call->args); break;
        case 1: SystemInteropJS_CallDelegate(call->args); break;
        case 2: SystemInteropJS_CompleteTask(call->args); break;
        case 3: SystemInteropJS_ReleaseJSOwnedObjectByGCHandle(call->args); break;
        case 4: SystemInteropJS_BindAssemblyExports(call->args); break;
        case 5: SystemInteropJS_CallJSExport(call->methodHandle, call->args); break;
        default: abort();
    }
}

static void run_posted_export(void* arg)
{
    export_call* call = (export_call*)arg;
    invoke_export(call);
    free(call->args);
    free(call);
}

static void run_sent_export(void* arg)
{
    export_call* call = (export_call*)arg;
    s_beforeSyncJSExport(call->args);
    invoke_export(call);
    s_afterSyncJSExport(call->args);
}

void SystemInteropJS_PostExportCall(pthread_t targetThread, int32_t exportIndex, int32_t methodHandle, void* args)
{
    export_call* call = (export_call*)malloc(sizeof(export_call));
    if (call == NULL)
    {
        abort();
    }
    call->exportIndex = exportIndex;
    call->methodHandle = methodHandle;
    call->args = args;
    if (!emscripten_proxy_async(emscripten_proxy_get_system_queue(), targetThread, run_posted_export, call))
    {
        abort();
    }
}

void SystemInteropJS_SendExportCall(pthread_t targetThread, int32_t exportIndex, int32_t methodHandle, void* args)
{
    export_call call = { exportIndex, methodHandle, args };
    if (!emscripten_proxy_sync(emscripten_proxy_get_system_queue(), targetThread, run_sent_export, &call))
    {
        abort();
    }
}

void* SystemInteropJS_GetCurrentThreadId(void)
{
    return (void*)pthread_self();
}

void SystemInteropJS_InstallWebWorkerInterop(void* proxyContextGCHandle, void* beforeSyncJSExport, void* afterSyncJSExport, void* pumpHandler)
{
    s_beforeSyncJSExport = (js_export_hook)beforeSyncJSExport;
    s_afterSyncJSExport = (js_export_hook)afterSyncJSExport;
    s_pump = (synchronization_context_pump)pumpHandler;
}

void SystemInteropJS_UninstallWebWorkerInterop(void)
{
    s_pump = NULL;
}

static void run_pump(void* arg)
{
    if (s_pump != NULL)
    {
        s_pump();
    }
}

static void schedule_pump(void* arg)
{
    emscripten_set_timeout(run_pump, 0, NULL);
}

void SystemInteropJS_ScheduleSynchronizationContext(pthread_t targetThread)
{
    if (pthread_equal(targetThread, pthread_self()))
    {
        schedule_pump(NULL);
    }
    else if (!emscripten_proxy_async(emscripten_proxy_get_system_queue(), targetThread, schedule_pump, NULL))
    {
        abort();
    }
}
#endif // __EMSCRIPTEN_PTHREADS__
