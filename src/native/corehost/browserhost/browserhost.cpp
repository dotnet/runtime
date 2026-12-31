// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include <cstdio>
#include <vector>

#ifdef __EMSCRIPTEN_PTHREADS__
#include <cerrno>
#include <emscripten/eventloop.h>
#include <emscripten/proxying.h>
#include <map>
#include <memory>
#include <mutex>
#include <new>
#include <pthread.h>
#include <string>
#endif

#include <pal.h>
#include <minipal/utils.h>
#include <host_runtime_contract.h>

typedef void (*coreclr_error_writer_callback_fn)(const char* line);
extern "C"
{
    pal::hresult_t coreclr_initialize(
        const char* exePath,
        const char* appDomainFriendlyName,
        int propertyCount,
        const char** propertyKeys,
        const char** propertyValues,
        void** hostHandle,
        unsigned int* domainId);

    pal::hresult_t coreclr_shutdown_2(
        void* hostHandle,
        unsigned int domainId,
        int* latchedExitCode);

    pal::hresult_t coreclr_execute_assembly(
        void* hostHandle,
        unsigned int domainId,
        int argc,
        const char** argv,
        const char* managedAssemblyPath,
        unsigned int* exitCode);

    pal::hresult_t coreclr_create_delegate(
        void* hostHandle,
        unsigned int domainId,
        const char* entryPointAssemblyName,
        const char* entryPointTypeName,
        const char* entryPointMethodName,
        void** delegate);

    pal::hresult_t coreclr_set_error_writer(
        coreclr_error_writer_callback_fn error_writer);

#if !GEN_PINVOKE
    const void* SystemResolveDllImport(const char* name);
    const void* SystemJSResolveDllImport(const char* name);
    const void* SystemJSInteropResolveDllImport(const char* name);
    const void* GlobalizationResolveDllImport(const char* name);
    const void* CompressionResolveDllImport(const char* name);
#endif // not GEN_PINVOKE

#ifndef __EMSCRIPTEN_PTHREADS__
    bool BrowserHost_ExternalAssemblyProbe(const char* pathPtr, /*out*/ void **outDataStartPtr, /*out*/ int64_t* outSize);
#endif
}

#ifdef __EMSCRIPTEN_PTHREADS__
struct RegisteredAssembly
{
    void* data;
    uint32_t size;
};

// The binder can probe from any pthread, independently of the JavaScript realm that loaded the image.
static std::mutex s_loadedAssembliesLock;
static std::map<std::string, RegisteredAssembly, std::less<>> s_loadedAssemblies;

extern "C" void BrowserHost_RegisterAssembly(const char* path, void* data, uint32_t size)
{
    std::lock_guard lock(s_loadedAssembliesLock);
    s_loadedAssemblies.insert_or_assign(path, RegisteredAssembly{ data, size });
}

static bool BrowserHost_ExternalAssemblyProbe(const char* path, void** data, int64_t* size)
{
    std::lock_guard lock(s_loadedAssembliesLock);
    auto assembly = s_loadedAssemblies.find(path);
    if (assembly == s_loadedAssemblies.end())
    {
        const char* lastSlash = strrchr(path, '/');
        if (lastSlash != nullptr)
        {
            assembly = s_loadedAssemblies.find(lastSlash + 1);
        }
    }

    if (assembly == s_loadedAssemblies.end())
    {
        *data = nullptr;
        *size = 0;
        return false;
    }

    *data = assembly->second.data;
    *size = assembly->second.size;
    return true;
}
#endif

// The current CoreCLR instance details.
static void* CurrentClrInstance;
static unsigned int CurrentAppDomainId;

static void log_error_info(const char* line)
{
    std::fprintf(stderr, "log error: %s\n", line);
}

#if GEN_PINVOKE
const void* callhelpers_pinvoke_override(const char* library_name, const char* entry_point_name);
#else
static const void* pinvoke_override(const char* library_name, const char* entry_point_name)
{
    if (strcmp(library_name, "libSystem.Native") == 0)
    {
        return SystemResolveDllImport(entry_point_name);
    }
    if (strcmp(library_name, "libSystem.Native.Browser") == 0)
    {
        return SystemJSResolveDllImport(entry_point_name);
    }
    if (strcmp(library_name, "libSystem.Runtime.InteropServices.JavaScript.Native") == 0)
    {
        return SystemJSInteropResolveDllImport(entry_point_name);
    }
    if (strcmp(library_name, "libSystem.IO.Compression.Native") == 0)
    {
        return CompressionResolveDllImport(entry_point_name);
    }
    // duplicates https://github.com/dotnet/runtime/blob/7a33b4bb6ced097f081b1eeab575cfb1c8c88bb5/src/coreclr/vm/pinvokeoverride.cpp#L21-L36 for clarity
    if (strcmp(library_name, "libSystem.Globalization.Native") == 0)
    {
        return GlobalizationResolveDllImport(entry_point_name);
    }

    return nullptr;
}
#endif // GEN_PINVOKE

static host_runtime_contract host_contract = { sizeof(host_runtime_contract), nullptr };

extern "C" void* BrowserHost_CreateHostContract(void)
{
#if GEN_PINVOKE
    host_contract.pinvoke_override = &callhelpers_pinvoke_override;
#else
    host_contract.pinvoke_override = &pinvoke_override;
#endif // GEN_PINVOKE
    host_contract.external_assembly_probe = &BrowserHost_ExternalAssemblyProbe;
    return &host_contract;
}

extern "C" int BrowserHost_InitializeDotnet(int propertiesCount, const char** propertyKeys, const char** propertyValues)
{
    coreclr_set_error_writer(log_error_info);

    int retval = coreclr_initialize("/managed", "corehost", propertiesCount, propertyKeys, propertyValues, &CurrentClrInstance, &CurrentAppDomainId);

    if (retval < 0)
    {
        std::fprintf(stderr, "coreclr_initialize failed - Error: 0x%08x\n", retval);
        return -1;
    }
    return 0;
}

static bool executeAssemblyFailed = false;
extern "C" int BrowserHost_ExecuteAssembly(const char* assemblyPath, int argc, const char** argv)
{
    executeAssemblyFailed = false;
    int exit_code = 0;
    int retval = coreclr_execute_assembly(CurrentClrInstance, CurrentAppDomainId, argc, argv, assemblyPath, (uint32_t*)&exit_code);

    if (retval < 0)
    {
        std::fprintf(stderr, "coreclr_execute_assembly failed - Error: 0x%08x\n", retval);
        executeAssemblyFailed = true;
        return -1;
    }
    return exit_code;
}

extern "C" int BrowserHost_ShutdownDotnet(int exit_code)
{
    if (executeAssemblyFailed)
    {
        return exit_code;
    }

    int latched_exit_code = exit_code;
    int result = coreclr_shutdown_2(CurrentClrInstance, CurrentAppDomainId, &latched_exit_code);
    if (result < 0)
    {
        std::fprintf(stderr, "coreclr_shutdown_2 failed - Error: 0x%08x\n", result);
        return -1;
    }

    return latched_exit_code;
}

#ifdef __EMSCRIPTEN_PTHREADS__
extern "C" void BrowserHost_NotifyMainRequest(int status);
extern "C" void CoreCLR_SetBrowserMainThreadDispatcher(bool (*post)(void (*)(void*), void*, bool*, bool));
extern "C" void SystemInteropJS_StartMainInterop(uint32_t mailbox, const char* loader, const char* runtime);

static pthread_t s_mainThread;
static em_proxying_queue* s_mainQueue;
static std::mutex s_mainDispatchLock;
static bool s_mainStopping;

static bool PostMainContinuation(void (*callback)(void*), void* arg, bool* stopping = nullptr, bool afterYield = false)
{
    std::lock_guard lock(s_mainDispatchLock);
    if (stopping != nullptr)
        *stopping = s_mainStopping;
    if (s_mainStopping)
        return false;

    if (afterYield && pthread_equal(pthread_self(), s_mainThread))
    {
        // The proxy queue can drain a new continuation in the same Worker turn.
        emscripten_async_call(callback, arg, 0);
        return true;
    }

    return emscripten_proxy_async(s_mainQueue, s_mainThread, callback, arg);
}

struct MainRequest
{
    const char* assemblyPath;
    int count;
    const char** first;
    const char** second;
    int status;
};

static void* InitializeMainThread(void* arg)
{
    std::unique_ptr<MainRequest> request(static_cast<MainRequest*>(arg));
    const int status = BrowserHost_InitializeDotnet(request->count, request->first, request->second);
    if (status == 0)
    {
        CoreCLR_SetBrowserMainThreadDispatcher(&PostMainContinuation);
        // Return to the Worker event loop without releasing this pthread.
        emscripten_runtime_keepalive_push();
    }
    BrowserHost_NotifyMainRequest(status);
    return nullptr;
}

extern "C" int BrowserHost_StartMainThread(int count, const char** keys, const char** values)
{
    auto request = std::unique_ptr<MainRequest>(new (std::nothrow) MainRequest{ nullptr, count, keys, values, 0 });
    if (!request)
        return ENOMEM;

    s_mainQueue = em_proxying_queue_create();
    if (s_mainQueue == nullptr)
        return ENOMEM;

    pthread_attr_t attributes;
    int result = pthread_attr_init(&attributes);
    if (result == 0)
    {
        // Match the native stack size previously used by Main on the owner.
        result = pthread_attr_setstacksize(&attributes, 2 * 1024 * 1024);
        if (result == 0)
        {
            MainRequest* argument = request.release();
            result = pthread_create(&s_mainThread, &attributes, &InitializeMainThread, argument);
            if (result != 0)
                request.reset(argument);
        }
        pthread_attr_destroy(&attributes);
    }

    if (result != 0)
    {
        em_proxying_queue_destroy(s_mainQueue);
        s_mainQueue = nullptr;
    }
    return result;
}

extern "C" int BrowserHost_PostMainAssembly(const char* path, int argc, const char** argv)
{
    auto* request = new (std::nothrow) MainRequest{ path, argc, argv, nullptr, 0 };
    if (request == nullptr)
        return ENOMEM;

    if (!emscripten_proxy_callback(s_mainQueue, s_mainThread,
        [](void* arg)
        {
            auto* request = static_cast<MainRequest*>(arg);
            BrowserHost_ExecuteAssembly(request->assemblyPath, request->count, request->first);
            request->status = executeAssemblyFailed ? -1 : 0;
        },
        [](void* arg)
        {
            std::unique_ptr<MainRequest> request(static_cast<MainRequest*>(arg));
            BrowserHost_NotifyMainRequest(request->status);
        },
        [](void* arg)
        {
            delete static_cast<MainRequest*>(arg);
            BrowserHost_NotifyMainRequest(-1);
        }, request))
    {
        delete request;
        return EINVAL;
    }

    return 0;
}

extern "C" int BrowserHost_StartMainInterop(uint32_t mailbox, const char* loader, const char* runtime)
{
    struct InteropRequest
    {
        const char* loader;
        const char* runtime;
        uint32_t mailbox;
    };

    InteropRequest* request = new (std::nothrow) InteropRequest{ loader, runtime, mailbox };
    if (request == nullptr)
        return ENOMEM;

    if (!PostMainContinuation([](void* arg)
    {
        std::unique_ptr<InteropRequest> request(static_cast<InteropRequest*>(arg));
        SystemInteropJS_StartMainInterop(request->mailbox, request->loader, request->runtime);
    }, request))
    {
        delete request;
        return EINVAL;
    }

    return 0;
}

extern "C" uintptr_t BrowserHost_GetMainThread()
{
    return static_cast<uintptr_t>(s_mainThread);
}

extern "C" bool BrowserHost_StopMainThread()
{
    std::lock_guard lock(s_mainDispatchLock);
    if (s_mainStopping)
        return false;
    s_mainStopping = emscripten_proxy_async(s_mainQueue, s_mainThread,
        [](void*)
        {
            // Unwind only after Emscripten has returned from processing its proxy queue.
            emscripten_async_call([](void*)
            {
                emscripten_runtime_keepalive_pop();
                pthread_exit(nullptr);
            }, nullptr, 0);
        }, nullptr);
    return s_mainStopping;
}

extern "C" int BrowserHost_TryJoinMainThread()
{
    const int result = pthread_tryjoin_np(s_mainThread, nullptr);
    if (result == EBUSY)
        return 1;
    if (result != 0)
        return -result;

    em_proxying_queue_destroy(s_mainQueue);
    s_mainQueue = nullptr;
    return 0;
}
#endif
