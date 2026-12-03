// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <vector>
#ifdef __EMSCRIPTEN_PTHREADS__
#include <pthread.h>
#include <emscripten/eventloop.h>
#include <emscripten/proxying.h>
#endif // __EMSCRIPTEN_PTHREADS__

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

    bool BrowserHost_ExternalAssemblyProbe(const char* pathPtr, /*out*/ void **outDataStartPtr, /*out*/ int64_t* outSize);
}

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

#ifdef __EMSCRIPTEN_PTHREADS__
extern "C" void BrowserHost_InitializeDotnetCompleted(int result, pthread_t deputyThread, pthread_t ioThread);
extern "C" void BrowserHost_ExecuteAssemblyFailed();
extern "C" void SystemInteropJS_InstallMainSynchronizationContext(void* arguments);

static int s_propertiesCount;
static const char** s_propertyKeys;
static const char** s_propertyValues;
static void* s_interopArguments;
static pthread_t s_ioThread;

static void* IoThread(void*)
{
    emscripten_runtime_keepalive_push();
    return nullptr;
}

static void* DeputyThread(void*)
{
    emscripten_runtime_keepalive_push();
    int result = BrowserHost_InitializeDotnet(s_propertiesCount, s_propertyKeys, s_propertyValues);
    if (result == 0 && s_interopArguments != nullptr)
    {
        SystemInteropJS_InstallMainSynchronizationContext(s_interopArguments);
    }
    BrowserHost_InitializeDotnetCompleted(result, pthread_self(), s_ioThread);
    return nullptr;
}

static int StartDetachedThread(pthread_t* thread, void* (*start)(void*))
{
    if (pthread_create(thread, nullptr, start, nullptr) != 0)
    {
        return -1;
    }
    pthread_detach(*thread);
    return 0;
}

extern "C" int BrowserHost_StartInitializeDotnet(int propertiesCount, const char** propertyKeys, const char** propertyValues, void* interopArguments)
{
    const char* diagnosticPorts = getenv("DOTNET_DiagnosticPorts");
    if (diagnosticPorts != nullptr && strcmp(diagnosticPorts, "js://ready") == 0)
    {
        unsetenv("DOTNET_DiagnosticPorts");
    }

    s_propertiesCount = propertiesCount;
    s_propertyKeys = propertyKeys;
    s_propertyValues = propertyValues;
    s_interopArguments = interopArguments;

    pthread_t deputyThread;
    if (StartDetachedThread(&s_ioThread, IoThread) != 0)
    {
        return -1;
    }
    return StartDetachedThread(&deputyThread, DeputyThread);
}

struct ExecuteAssemblyRequest
{
    char* assemblyPath;
    std::vector<char*> arguments;
};

static void ExecuteAssemblyOnDeputy(void* data)
{
    ExecuteAssemblyRequest* request = static_cast<ExecuteAssemblyRequest*>(data);
    BrowserHost_ExecuteAssembly(request->assemblyPath, static_cast<int>(request->arguments.size()), const_cast<const char**>(request->arguments.data()));
    if (executeAssemblyFailed)
    {
        BrowserHost_ExecuteAssemblyFailed();
    }

    for (char* argument : request->arguments)
    {
        free(argument);
    }
    free(request->assemblyPath);
    delete request;
}

extern "C" int BrowserHost_PostExecuteAssembly(pthread_t deputyThread, const char* assemblyPath, int argc, const char** argv)
{
    ExecuteAssemblyRequest* request = new ExecuteAssemblyRequest();
    request->assemblyPath = strdup(assemblyPath);
    for (int i = 0; i < argc; i++)
    {
        request->arguments.push_back(strdup(argv[i]));
    }
    return emscripten_proxy_async(emscripten_proxy_get_system_queue(), deputyThread, ExecuteAssemblyOnDeputy, request) ? 0 : -1;
}
#endif // __EMSCRIPTEN_PTHREADS__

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
