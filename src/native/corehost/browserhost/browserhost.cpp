// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include <cstdio>
#include <vector>

#ifdef FEATURE_MULTITHREADING
#include <cstdlib>
#include <map>
#include <mutex>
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

#ifndef FEATURE_MULTITHREADING
    bool BrowserHost_ExternalAssemblyProbe(const char* pathPtr, /*out*/ void **outDataStartPtr, /*out*/ int64_t* outSize);
#endif
}

#ifdef FEATURE_MULTITHREADING
struct RegisteredAssembly
{
    void* data;
    uint32_t size;
};

// The binder can probe on any worker, including while the browser main thread is blocked.
static std::mutex s_loadedAssembliesLock;
static std::map<std::string, RegisteredAssembly, std::less<>> s_loadedAssemblies;

extern "C" void BrowserHost_RegisterAssembly(const char* path, const char* shortName, void* data, uint32_t size) noexcept
{
    std::lock_guard lock(s_loadedAssembliesLock);
    s_loadedAssemblies.insert_or_assign(path, RegisteredAssembly{ data, size });
    s_loadedAssemblies.insert_or_assign(shortName, RegisteredAssembly{ data, size });
}

static bool BrowserHost_ExternalAssemblyProbe(const char* path, void** data, int64_t* size)
{
    std::lock_guard lock(s_loadedAssembliesLock);
    using Iterator = decltype(s_loadedAssemblies)::const_iterator;
    Iterator assembly = s_loadedAssemblies.find(path);
    if (assembly == s_loadedAssemblies.end())
    {
        const char* lastSlash = strrchr(path, '/');
        if (lastSlash != nullptr)
            assembly = s_loadedAssemblies.find(lastSlash + 1);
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
#endif // FEATURE_MULTITHREADING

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

#ifdef FEATURE_MULTITHREADING
// The UI thread never runs managed code. VM initialization, Main and JSExports run on
// the main managed thread, driven by its interop mailbox, see interop_mailbox.c.
extern "C" void SystemInteropJS_SetHostHandler(int32_t (*handler)(int32_t op, int32_t arg0, int32_t arg1));
extern "C" void SystemInteropJS_RunMainThread(void);
// Generated reverse thunk for JavaScriptExports.InstallMainSynchronizationContext.
extern "C" void SystemInteropJS_InstallMainSynchronizationContext(void);

// Keep in sync with host.ts.
#define BROWSER_HOST_OP_INITIALIZE 64
#define BROWSER_HOST_OP_EXECUTE_ASSEMBLY 65

// Matches BrowserHostStackSize, which the UI thread used to run Main.
#define BROWSER_HOST_MAIN_THREAD_STACK_SIZE (2 * 1024 * 1024)

static int32_t BrowserHost_HandleMainThreadRequest(int32_t op, int32_t arg0, int32_t arg1)
{
    void** args = reinterpret_cast<void**>(static_cast<intptr_t>(arg1));
    switch (op)
    {
        case BROWSER_HOST_OP_INITIALIZE:
        {
            int result = BrowserHost_InitializeDotnet(arg0, static_cast<const char**>(args[0]), static_cast<const char**>(args[1]));
            if (result == 0)
            {
                // Pairs this thread with the UI realm, before any JSExport. Also apps which never run Main use JS interop.
                // Async Main and JSExport continuations resume on this thread.
                SystemInteropJS_InstallMainSynchronizationContext();
            }
            return result;
        }
        case BROWSER_HOST_OP_EXECUTE_ASSEMBLY:
            return BrowserHost_ExecuteAssembly(static_cast<const char*>(args[0]), arg0, static_cast<const char**>(args[1]));
        default:
            std::abort();
    }
}

static void* BrowserHost_MainThread(void*)
{
    SystemInteropJS_SetHostHandler(&BrowserHost_HandleMainThreadRequest);
    SystemInteropJS_RunMainThread();
    return nullptr;
}

extern "C" void BrowserHost_StartMainThread(void)
{
    static std::once_flag started;
    std::call_once(started, []
    {
        pthread_attr_t attr;
        pthread_attr_init(&attr);
        pthread_attr_setstacksize(&attr, BROWSER_HOST_MAIN_THREAD_STACK_SIZE);
        pthread_attr_setdetachstate(&attr, PTHREAD_CREATE_DETACHED);
        pthread_t thread;
        if (pthread_create(&thread, &attr, &BrowserHost_MainThread, nullptr) != 0)
        {
            std::fprintf(stderr, "Failed to create the main managed thread\n");
            std::abort();
        }
        pthread_attr_destroy(&attr);
    });
}
#endif // FEATURE_MULTITHREADING
