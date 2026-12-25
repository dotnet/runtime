// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.


//*****************************************************************************
// exports.cpp
//
// Implementation for the interface exposed by coreclr
//

//*****************************************************************************

#include "stdafx.h"
#include <utilcode.h>
#include <corhost.h>
#include <configuration.h>
#include <minipal.h>
#ifdef TARGET_UNIX
#include <minipal/descriptorlimit.h>
#include <minipal/memorybarrierprocesswide.h>
#include <signal.h>
#endif
#include "../../vm/ceemain.h"
#include "../../runtime/ProcessEnvironment.h"
#ifdef FEATURE_GDBJIT
#include "../../vm/gdbjithelpers.h"
#endif // FEATURE_GDBJIT
#include "bundle.h"
#include "pinvokeoverride.h"
#include <hostinformation.h>
#include <corehost/host_runtime_contract.h>

#define ASSERTE_ALL_BUILDS(expr) _ASSERTE_ALL_BUILDS((expr))

#ifdef TARGET_UNIX
#define NO_HOSTING_API_RETURN_ADDRESS ((void*)UINTPTR_MAX)
void* g_hostingApiReturnAddress = NO_HOSTING_API_RETURN_ADDRESS;

class HostingApiFrameHolder
{
public:
    HostingApiFrameHolder(void* returnAddress)
    {
        g_hostingApiReturnAddress = returnAddress;
    }

    ~HostingApiFrameHolder()
    {
        g_hostingApiReturnAddress = NO_HOSTING_API_RETURN_ADDRESS;
    }
};

#ifdef TARGET_LINUX_MUSL
// On MUSL, the stack range reported for the primary thread by pthread_attr_getstack is
// about 128kB, even though the stack can grow dynamically. That makes
// RuntimeHelpers.[Try]EnsureSufficientExecutionStack fail in real-life scenarios.
// Touching the stack moves the reported limit to the default thread stack size.
__attribute__((noinline, NOOPT_ATTRIBUTE))
static void EnsurePrimaryStackSize()
{
    volatile uint8_t *s = (uint8_t *)_alloca(GetDefaultNativeThreadStackSize());
    *s = 0;
}
#endif // TARGET_LINUX_MUSL
#endif // TARGET_UNIX

// Holder for const wide strings
typedef NewArrayHolder<const WCHAR> ConstWStringHolder;

// Holder for array of wide strings
class ConstWStringArrayHolder final
{
    struct Traits
    {
        struct Type
        {
            LPCWSTR* values;
            int count;
        };

        static Type Default() { return {}; }

        static void Free(Type array) noexcept
        {
            if (array.values != nullptr)
            {
                for (int i = 0; i < array.count; i++)
                {
                    delete[] array.values[i];
                }
                delete[] array.values;
            }
        }
    };

    LifetimeHolder<Traits> m_array;

public:
    void Set(LPCWSTR* value, int cElements)
    {
        m_array = Traits::Type{ value, cElements };
    }

    operator LPCWSTR*() const
    {
        return static_cast<Traits::Type>(m_array).values;
    }
};

// Returns true for known host properties that do not need to be stored as CLR configuration.
// The runtime parses these into binder/AppDomain structures during AppDomain creation, so it
// does not need to also keep the original raw strings around in the CLR config knobs.
static bool IsKnownHostProperty(LPCSTR key)
{
    return strcmp(key, HOST_PROPERTY_TRUSTED_PLATFORM_ASSEMBLIES) == 0
        || strcmp(key, HOST_PROPERTY_NATIVE_DLL_SEARCH_DIRECTORIES) == 0
        || strcmp(key, HOST_PROPERTY_PLATFORM_RESOURCE_ROOTS) == 0
        || strcmp(key, HOST_PROPERTY_APP_PATHS) == 0;
}

struct HostPropertyArrays final
{
    int count;
    const char** keys;
    LPCWSTR* keysW;
    LPCWSTR* valuesW;
};

// Frees the key and value arrays and the wide-string copies of the known host probing-path
// properties. The remaining strings are handed to the CLR configuration knobs, which retain
// them for the process lifetime, so they are not freed here.
struct HostPropertyArraysTraits final
{
    using Type = HostPropertyArrays;
    static Type Default() { return {}; }
    static void Free(Type arrays)
    {
        for (int i = 0; i < arrays.count; ++i)
        {
            if (IsKnownHostProperty(arrays.keys[i]))
            {
                delete[] arrays.keysW[i];
                delete[] arrays.valuesW[i];
            }
        }

        delete[] arrays.keysW;
        delete[] arrays.valuesW;
    }
};

// Convert 8 bit string to unicode
static LPCWSTR StringToUnicode(LPCSTR str)
{
    size_t cch = strlen(str) + 1;
    size_t length = minipal_get_length_utf8_to_utf16(str, cch, 0);
    ASSERTE_ALL_BUILDS(length != 0);

    LPWSTR result = new (nothrow) WCHAR[length];
    ASSERTE_ALL_BUILDS(result != NULL);

    length = minipal_convert_utf8_to_utf16(str, cch, (CHAR16_T*)result, length, 0);
    ASSERTE_ALL_BUILDS(length != 0);

    return result;
}

// Convert 8 bit string array to unicode string array
static LPCWSTR* StringArrayToUnicode(int argc, LPCSTR* argv)
{
    LPCWSTR* argvW = nullptr;

    if (argc > 0)
    {
        argvW = new (nothrow) LPCWSTR[argc];
        ASSERTE_ALL_BUILDS(argvW != 0);

        for (int i = 0; i < argc; i++)
        {
            argvW[i] = StringToUnicode(argv[i]);
        }
    }

    return argvW;
}

static void InitializeStartupFlags(STARTUP_FLAGS* startupFlagsRef)
{
    STARTUP_FLAGS startupFlags = static_cast<STARTUP_FLAGS>(0);

    if (Configuration::GetKnobBooleanValue(W("System.GC.Concurrent"), CLRConfig::UNSUPPORTED_gcConcurrent))
    {
        startupFlags = static_cast<STARTUP_FLAGS>(startupFlags | STARTUP_CONCURRENT_GC);
    }
    if (Configuration::GetKnobBooleanValue(W("System.GC.Server"), CLRConfig::UNSUPPORTED_gcServer))
    {
        startupFlags = static_cast<STARTUP_FLAGS>(startupFlags | STARTUP_SERVER_GC);
    }
    if (Configuration::GetKnobBooleanValue(W("System.GC.RetainVM"), CLRConfig::UNSUPPORTED_GCRetainVM))
    {
        startupFlags = static_cast<STARTUP_FLAGS>(startupFlags | STARTUP_HOARD_GC_VM);
    }

    *startupFlagsRef = startupFlags;
}

static void ConvertConfigPropertiesToUnicode(
    const char** propertyKeys,
    const char** propertyValues,
    int propertyCount,
    LPCWSTR** propertyKeysWRef,
    LPCWSTR** propertyValuesWRef,
    BundleProbeFn** bundleProbe,
    PInvokeOverrideFn** pinvokeOverride,
    host_runtime_contract** hostContract)
{
    LPCWSTR* propertyKeysW = new (nothrow) LPCWSTR[propertyCount];
    ASSERTE_ALL_BUILDS(propertyKeysW != nullptr);

    LPCWSTR* propertyValuesW = new (nothrow) LPCWSTR[propertyCount];
    ASSERTE_ALL_BUILDS(propertyValuesW != nullptr);

    for (int propertyIndex = 0; propertyIndex < propertyCount; ++propertyIndex)
    {
        propertyKeysW[propertyIndex] = StringToUnicode(propertyKeys[propertyIndex]);
        propertyValuesW[propertyIndex] = StringToUnicode(propertyValues[propertyIndex]);

        if (strcmp(propertyKeys[propertyIndex], HOST_PROPERTY_BUNDLE_PROBE) == 0)
        {
            // If this application is a single-file bundle, the bundle-probe callback
            // is passed in as the value of "BUNDLE_PROBE" property (encoded as a string).
            // The function in HOST_RUNTIME_CONTRACT is given priority over this property,
            // so we only set the bundle probe if it has not already been set.
            if (*bundleProbe == nullptr)
                *bundleProbe = (BundleProbeFn*)u16_strtoui64(propertyValuesW[propertyIndex], nullptr, 0);
        }
        else if (strcmp(propertyKeys[propertyIndex], HOST_PROPERTY_PINVOKE_OVERRIDE) == 0)
        {
            // If host provides a PInvoke override (typically in a single-file bundle),
            // the override callback is passed in as the value of "PINVOKE_OVERRIDE" property (encoded as a string).
            // The function in HOST_RUNTIME_CONTRACT is given priority over this property,
            // so we only set the p/invoke override if it has not already been set.
            if (*pinvokeOverride == nullptr)
                *pinvokeOverride = (PInvokeOverrideFn*)u16_strtoui64(propertyValuesW[propertyIndex], nullptr, 0);
        }
        else if (strcmp(propertyKeys[propertyIndex], HOST_PROPERTY_RUNTIME_CONTRACT) == 0)
        {
            // Host contract is passed in as the value of HOST_RUNTIME_CONTRACT property (encoded as a string).
            host_runtime_contract* hostContractLocal = (host_runtime_contract*)u16_strtoui64(propertyValuesW[propertyIndex], nullptr, 0);
            *hostContract = hostContractLocal;

            // Functions in HOST_RUNTIME_CONTRACT have priority over the individual properties
            // for callbacks, so we set them as long as the contract has a non-null function.
            if (hostContractLocal->bundle_probe != nullptr)
                *bundleProbe = hostContractLocal->bundle_probe;

            if (hostContractLocal->pinvoke_override != nullptr)
                *pinvokeOverride = hostContractLocal->pinvoke_override;
        }
    }

    *propertyKeysWRef = propertyKeysW;
    *propertyValuesWRef = propertyValuesW;
}

coreclr_error_writer_callback_fn g_errorWriter = nullptr;

//
// Set callback for writing error logging
//
// Parameters:
//  errorWriter             - callback that will be called for each line of the error info
//                          - passing in NULL removes a callback that was previously set
//
// Returns:
//  S_OK
//
extern "C"
DLLEXPORT
int coreclr_set_error_writer(coreclr_error_writer_callback_fn error_writer)
{
    g_errorWriter = error_writer;
    return S_OK;
}

#ifdef FEATURE_GDBJIT
GetInfoForMethodDelegate getInfoForMethodDelegate = NULL;
extern "C" int coreclr_create_delegate(void*, unsigned int, const char*, const char*, const char*, void**);
#endif //FEATURE_GDBJIT

//
// Initialize the CoreCLR. Creates and starts CoreCLR host and creates an app domain
//
// Parameters:
//  exePath                 - Absolute path of the executable that invoked the ExecuteAssembly (the native host application)
//  appDomainFriendlyName   - Friendly name of the app domain that will be created to execute the assembly
//  propertyCount           - Number of properties (elements of the following two arguments)
//  propertyKeys            - Keys of properties of the app domain
//  propertyValues          - Values of properties of the app domain
//  hostHandle              - Output parameter, handle of the created host
//  domainId                - Output parameter, id of the created app domain
//
// Returns:
//  HRESULT indicating status of the operation. S_OK if the assembly was successfully executed
//
extern "C"
NOINLINE
DLLEXPORT
int coreclr_initialize(
            const char* exePath,
            const char* appDomainFriendlyName,
            int propertyCount,
            const char** propertyKeys,
            const char** propertyValues,
            void** hostHandle,
            unsigned int* domainId)
{
    HRESULT hr;

    LPCWSTR* propertyKeysW;
    LPCWSTR* propertyValuesW;
    BundleProbeFn* bundleProbe = nullptr;
    PInvokeOverrideFn* pinvokeOverride = nullptr;
    host_runtime_contract* hostContract = nullptr;

#ifdef TARGET_UNIX
    HostingApiFrameHolder apiFrameHolder(_ReturnAddress());
#endif

    ConvertConfigPropertiesToUnicode(
        propertyKeys,
        propertyValues,
        propertyCount,
        &propertyKeysW,
        &propertyValuesW,
        &bundleProbe,
        &pinvokeOverride,
        &hostContract);

#ifdef TARGET_UNIX
    if (!minipal_increase_descriptor_limit())
    {
        // We can continue if this fails; we'll just have problems if
        // we use large numbers of threads or have many open files.
    }

    // Initialize before the first thread is created for faster load on Linux.
    if (!minipal_initialize_memory_barrier_process_wide())
    {
        return HRESULT_FROM_WIN32(ERROR_PALINIT_INITIALIZE_FLUSH_PROCESS_WRITE_BUFFERS);
    }

#ifdef TARGET_LINUX_MUSL
    EnsurePrimaryStackSize();
#endif

    // The default action for SIGPIPE is process termination. Ignore it, so that writing to
    // a socket or pipe whose other end is closed fails with EPIPE instead.
    signal(SIGPIPE, SIG_IGN);

    DWORD error = PAL_InitializeExceptionHandling(g_coreclr_embedded);
    hr = HRESULT_FROM_WIN32(error);
    if (FAILED(hr))
    {
        return hr;
    }

    CLRConfig::SetEnvironmentCallbacks(ProcessEnvironment_GetVariable, ProcessEnvironment_EnumerateVariablesUtf8);
#endif

    if (hostContract != nullptr)
    {
        HostInformation::SetContract(hostContract);
    }

    if (pinvokeOverride != nullptr)
    {
        PInvokeOverride::SetPInvokeOverride(pinvokeOverride, PInvokeOverride::Source::RuntimeConfiguration);
    }

    ReleaseHolder<ICLRRuntimeHost4> host;

    hr = CorHost2::CreateObject(IID_ICLRRuntimeHost4, (void**)&host);
    IfFailRet(hr);

    if (bundleProbe != nullptr)
    {
        static Bundle bundle(exePath, bundleProbe);
        Bundle::AppBundle = &bundle;
    }

    // Take ownership of the converted (unfiltered) property arrays. The unfiltered arrays
    // are passed to CreateAppDomainWithManager so the binder/AppDomain can parse them.
    // Afterward, the arrays and the excluded strings are freed. The other property strings
    // are handed to the CLR config knobs, which own them for the process lifetime.
    LifetimeHolder<HostPropertyArraysTraits> hostPropertiesHolder{ HostPropertyArrays{ propertyCount, propertyKeys, propertyKeysW, propertyValuesW } };

    // Build a filtered set of properties for the CLR config knobs that excludes probing path
    // properties (TPA, NATIVE_DLL_SEARCH_DIRECTORIES, PLATFORM_RESOURCE_ROOTS, APP_PATHS).
    // Those are parsed into binder/AppDomain structures during CreateAppDomainWithManager,
    // so the runtime does not need a duplicate copy held forever in the CLR config knobs.
    // The TPA list in particular can be tens of KB.
    LPCWSTR* configKeysW = new (nothrow) LPCWSTR[propertyCount];
    ASSERTE_ALL_BUILDS(configKeysW != nullptr);
    LPCWSTR* configValuesW = new (nothrow) LPCWSTR[propertyCount];
    ASSERTE_ALL_BUILDS(configValuesW != nullptr);

    int configPropertyCount = 0;
    for (int i = 0; i < propertyCount; ++i)
    {
        if (IsKnownHostProperty(propertyKeys[i]))
            continue;

        configKeysW[configPropertyCount] = propertyKeysW[i];
        configValuesW[configPropertyCount] = propertyValuesW[i];
        ++configPropertyCount;
    }

    // Configuration takes ownership of the filtered arrays and the strings they reference
    Configuration::InitializeConfigurationKnobs(configPropertyCount, configKeysW, configValuesW);

#ifdef TARGET_UNIX
    if (Configuration::GetKnobBooleanValue(W("System.Runtime.CrashReportBeforeSignalChaining"), CLRConfig::INTERNAL_CrashReportBeforeSignalChaining))
    {
        PAL_EnableCrashReportBeforeSignalChaining();
    }
#endif

    STARTUP_FLAGS startupFlags;
    InitializeStartupFlags(&startupFlags);

    hr = host->SetStartupFlags(startupFlags);
    IfFailRet(hr);

    hr = host->Start();
    IfFailRet(hr);

    ConstWStringHolder appDomainFriendlyNameW(StringToUnicode(appDomainFriendlyName));
    hr = host->CreateAppDomainWithManager(
        appDomainFriendlyNameW,
        0,
        NULL,                    // Name of the assembly that contains the AppDomainManager implementation
        NULL,                    // The AppDomainManager implementation type name
        propertyCount,
        propertyKeysW,
        propertyValuesW,
        (DWORD *)domainId);

    if (SUCCEEDED(hr))
    {
        *hostHandle = host.Detach();
#ifdef FEATURE_GDBJIT
        HRESULT createDelegateResult;
        createDelegateResult = coreclr_create_delegate(*hostHandle,
                                                       *domainId,
                                                       "SOS.NETCore",
                                                       "SOS.SymbolReader",
                                                       "GetInfoForMethod",
                                                       (void**)&getInfoForMethodDelegate);

#if defined(_DEBUG)
        if (!SUCCEEDED(createDelegateResult))
        {
            fprintf(stderr,
                    "Can't create delegate for 'SOS.SymbolReader.GetInfoForMethod' "
                    "method - status: 0x%08x\n", createDelegateResult);
        }
#endif // _DEBUG

#endif
    }
    return hr;
}

//
// Shutdown CoreCLR. It unloads the app domain and stops the CoreCLR host.
//
// Parameters:
//  hostHandle              - Handle of the host
//  domainId                - Id of the domain
//
// Returns:
//  HRESULT indicating status of the operation. S_OK if the assembly was successfully executed
//
extern "C"
DLLEXPORT
int coreclr_shutdown(
            void* hostHandle,
            unsigned int domainId)
{
    ReleaseHolder<ICLRRuntimeHost4> host(reinterpret_cast<ICLRRuntimeHost4*>(hostHandle));

    HRESULT hr = host->UnloadAppDomain(domainId, true); // Wait until done
    IfFailRet(hr);

    hr = host->Stop();

#ifdef TARGET_UNIX
    PAL_Shutdown();
#endif

    return hr;
}

//
// Shutdown CoreCLR. It unloads the app domain and stops the CoreCLR host.
//
// Parameters:
//  hostHandle              - Handle of the host
//  domainId                - Id of the domain
//  latchedExitCode         - Latched exit code after domain unloaded
//
// Returns:
//  HRESULT indicating status of the operation. S_OK if the assembly was successfully executed
//
extern "C"
DLLEXPORT
int coreclr_shutdown_2(
            void* hostHandle,
            unsigned int domainId,
            int* latchedExitCode)
{
    ReleaseHolder<ICLRRuntimeHost4> host(reinterpret_cast<ICLRRuntimeHost4*>(hostHandle));

    HRESULT hr = host->UnloadAppDomain2(domainId, true, latchedExitCode); // Wait until done
    IfFailRet(hr);

    hr = host->Stop();

#ifdef TARGET_UNIX
    PAL_Shutdown();
#endif

    return hr;
}

//
// Create a native callable function pointer for a managed method.
//
// Parameters:
//  hostHandle              - Handle of the host
//  domainId                - Id of the domain
//  entryPointAssemblyName  - Name of the assembly which holds the custom entry point
//  entryPointTypeName      - Name of the type which holds the custom entry point
//  entryPointMethodName    - Name of the method which is the custom entry point
//  delegate                - Output parameter, the function stores a native callable function pointer to the delegate at the specified address
//
// Returns:
//  HRESULT indicating status of the operation. S_OK if the assembly was successfully executed
//
extern "C"
DLLEXPORT
int coreclr_create_delegate(
            void* hostHandle,
            unsigned int domainId,
            const char* entryPointAssemblyName,
            const char* entryPointTypeName,
            const char* entryPointMethodName,
            void** delegate)
{
    ICLRRuntimeHost4* host = reinterpret_cast<ICLRRuntimeHost4*>(hostHandle);

    ConstWStringHolder entryPointAssemblyNameW(StringToUnicode(entryPointAssemblyName));
    ConstWStringHolder entryPointTypeNameW(StringToUnicode(entryPointTypeName));
    ConstWStringHolder entryPointMethodNameW(StringToUnicode(entryPointMethodName));

    HRESULT hr = host->CreateDelegate(
                            domainId,
                            entryPointAssemblyNameW,
                            entryPointTypeNameW,
                            entryPointMethodNameW,
                            (INT_PTR*)delegate);

    return hr;
}

//
// Execute a managed assembly with given arguments
//
// Parameters:
//  hostHandle              - Handle of the host
//  domainId                - Id of the domain
//  argc                    - Number of arguments passed to the executed assembly
//  argv                    - Array of arguments passed to the executed assembly
//  managedAssemblyPath     - Path of the managed assembly to execute (or NULL if using a custom entrypoint).
//  exitCode                - Exit code returned by the executed assembly
//
// Returns:
//  HRESULT indicating status of the operation. S_OK if the assembly was successfully executed
//
extern "C"
NOINLINE
DLLEXPORT
int coreclr_execute_assembly(
            void* hostHandle,
            unsigned int domainId,
            int argc,
            const char** argv,
            const char* managedAssemblyPath,
            unsigned int* exitCode)
{
    if (exitCode == NULL)
    {
        return HRESULT_FROM_WIN32(ERROR_INVALID_PARAMETER);
    }
    *exitCode = -1;

#ifdef TARGET_UNIX
    HostingApiFrameHolder apiFrameHolder(_ReturnAddress());
#endif

    ICLRRuntimeHost4* host = reinterpret_cast<ICLRRuntimeHost4*>(hostHandle);

    ConstWStringArrayHolder argvW;
    argvW.Set(StringArrayToUnicode(argc, argv), argc);

    ConstWStringHolder managedAssemblyPathW(StringToUnicode(managedAssemblyPath));

    HRESULT hr = host->ExecuteAssembly(domainId, managedAssemblyPathW, argc, argvW, (DWORD *)exitCode);
    IfFailRet(hr);

    return hr;
}

void LogErrorToHost(const char* format, ...)
{
    if (g_errorWriter != NULL)
    {
        char messageBuffer[1024];
        va_list args;
        va_start(args, format);
        _vsnprintf_s(messageBuffer, ARRAY_SIZE(messageBuffer), _TRUNCATE, format, args);
        g_errorWriter(messageBuffer);
        va_end(args);
    }
}
