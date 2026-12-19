// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Runtime headers
#include <coreclrhost.h>
#include <corehost/host_runtime_contract.h>
#include <minipal/debugger.h>

#include "corerun.hpp"
#include "dotenv.hpp"

#ifdef TARGET_WASMARCH
#include <pinvoke_override.hpp>
#endif // TARGET_WASMARCH

#ifdef TARGET_BROWSER
#include <emscripten/emscripten.h>
extern "C" char* BrowserHost_GetWebcilBundleAssemblyPaths(const char* directory);
#endif // TARGET_BROWSER

#include <cerrno>
#include <fstream>
#include <unordered_map>
#include <unordered_set>

#if defined(TARGET_BROWSER) && defined(FEATURE_MULTITHREADING)
#include <condition_variable>
#include <mutex>

extern "C" bool corerun_is_proxied_main();

static std::mutex s_managed_main_mutex;
static std::condition_variable s_managed_main_completed;
static bool s_managed_main_has_result;
static int s_managed_main_result;
static bool s_use_latched_exit_code;

extern "C" int CoreCLR_WaitForForegroundThreads();

extern "C" void corerun_set_managed_main_result(int result, int use_latched_exit_code)
{
    {
        std::lock_guard lock(s_managed_main_mutex);
        s_managed_main_result = result;
        s_use_latched_exit_code = use_latched_exit_code != 0;
        s_managed_main_has_result = true;
    }
    s_managed_main_completed.notify_one();
}
#endif

#if defined(TARGET_UNIX)
#include <dlfcn.h>
#endif

#if defined(TARGET_WINDOWS)
#include <windows.h>
#endif

using char_t = pal::char_t;
using string_t = pal::string_t;

struct configuration
{
    configuration() = default;
    configuration(const configuration&) = delete;
    configuration(configuration&&) = delete;
    configuration& operator=(const configuration&) = delete;
    configuration& operator=(configuration&&) = delete;

    ~configuration()
    {
        for (int i = 0; i < entry_assembly_argc; ++i)
        {
            ::free((void*)entry_assembly_argv[i]);
        }
        ::free(entry_assembly_argv);
    }

    //
    // Settings
    //

    // CLR path - user supplied location of coreclr binary and managed assemblies.
    string_t clr_path;

    // The full path to the Supplied managed entry assembly.
    string_t entry_assembly_fullpath;

    // Arguments to pass to managed entry assembly.
    int entry_assembly_argc;
    const char_t** entry_assembly_argv;

    // Collection of user-defined key/value pairs that will be appended
    // to the initialization of the runtime.
    std::vector<string_t> user_defined_keys;
    std::vector<string_t> user_defined_values;

    // Wait for debugger to be attached.
    bool wait_to_debug;

    // Perform self test.
    bool self_test;

    // configured .env file to load
    dotenv dotenv_configuration;
};

namespace envvar
{
    // Points to a path containing the CoreCLR binary.
    const char_t* coreRoot = W("CORE_ROOT");

    // Points to a path containing additional platform assemblies.
    const char_t* coreLibraries = W("CORE_LIBRARIES");

    // Variable used to preload a mock hostpolicy for testing.
    const char_t* mockHostPolicy = W("MOCK_HOSTPOLICY");

    // Variable used to indicate how app assemblies should be provided to the runtime
    // - CALLBACK: corerun will pass assembly names and paths via the host runtime contract
    // - PROPERTY: corerun will pass the paths via the TRUSTED_PLATFORM_ASSEMBLIES property
    // - EXTERNAL: corerun will pass an external assembly probe to the runtime for app assemblies
    // - Not set: same as CALLBACK
    // - The TPA list as a platform delimited list of paths. The same format as the system's PATH env var.
    const char_t* appAssemblies = W("APP_ASSEMBLIES");

    // Variable indicating if a callback to support platform-native R2R should be provided to the runtime
    const char_t* platformNativeR2R = W("PLATFORM_NATIVE_R2R");
}

static void wait_for_debugger()
{
    if (!minipal_can_check_for_native_debugger())
    {
        pal::fprintf(stdout, W("Debugger attach is not available on this platform\n"));
        return;
    }

    bool attached = minipal_is_native_debugger_present();
    if (!attached)
    {
        uint32_t pid = pal::get_process_id();
        pal::fprintf(stdout, W("Waiting for the debugger to attach (PID: %u). Press any key to continue ...\n"), pid);
        (void)getchar();
        attached = minipal_is_native_debugger_present();
    }

    if (attached)
    {
        pal::fprintf(stdout, W("Debugger is attached.\n"));
    }
    else
    {
        pal::fprintf(stdout, W("Debugger failed to attach.\n"));
    }
}

// N.B. It seems that CoreCLR doesn't always use the first instance of an assembly on the TPA list
// (for example, ni's may be preferred over il, even if they appear later). Therefore, when building
// the TPA only includes the first instance of a simple assembly name to allow users the opportunity to
// override Framework assemblies by placing dlls in %CORE_LIBRARIES%.
#ifdef TARGET_BROWSER
static void add_bundled_assemblies(std::unordered_map<string_t, string_t>& tpa, const string_t& directory)
{
    if (directory.empty())
        return;

    char* paths = BrowserHost_GetWebcilBundleAssemblyPaths(directory.c_str());
    std::string list(paths);
    ::free(paths);
    size_t start = 0;
    while (start < list.length())
    {
        size_t end = list.find('\n', start);
        if (end == std::string::npos)
            end = list.length();
        string_t path = list.substr(start, end - start);
        size_t name_start = path.find_last_of('/') + 1;
        string_t name = path.substr(name_start, path.length() - name_start - 4);
        tpa.emplace(std::move(name), std::move(path));
        start = end + 1;
    }
}
#endif

static std::unordered_map<string_t, string_t> build_tpa(const string_t& core_root, const string_t& core_libraries)
{
    static const char_t* const tpa_extensions[] =
    {
        W(".dll"),
        W(".exe"),
        nullptr
    };

    std::unordered_map<string_t, string_t> tpa;

    // Iterate over all extensions.
    for (const char_t* const* curr_ext = tpa_extensions; *curr_ext != nullptr; ++curr_ext)
    {
        const char_t* ext = *curr_ext;
        const size_t ext_len = pal::strlen(ext);

        // Iterate over all supplied directories.
        for (const string_t& dir : { core_libraries, core_root })
        {
            if (dir.empty())
                continue;

            assert(dir.back() == pal::dir_delim);
            pal::build_file_list(dir, ext, [&](const char_t* file)
                {
                    string_t file_local{ file };

                    // Strip the extension.
                    if (pal::string_ends_with(file_local, ext_len, ext))
                        file_local = file_local.substr(0, file_local.length() - ext_len);

                    return tpa.emplace(std::move(file_local), dir + file).second;
                });
#ifdef TARGET_BROWSER
            if (ext_len == 4 && pal::strcmp(ext, W(".dll")) == 0)
                add_bundled_assemblies(tpa, dir);
#endif
        }
    }

    return tpa;
}

static bool try_get_export(pal::mod_t mod, const char* symbol, void** fptr)
{
#ifndef TARGET_WASMARCH
    assert(mod != nullptr && symbol != nullptr && fptr != nullptr);
    *fptr = pal::get_module_symbol(mod, symbol);
    if (*fptr != nullptr)
        return true;
#else // !TARGET_WASMARCH
    if (!strcmp(symbol, "coreclr_initialize")){
        *fptr = (void*)coreclr_initialize;
        return true;
    } else if (!strcmp(symbol, "coreclr_execute_assembly")){
        *fptr = (void*)coreclr_execute_assembly;
        return true;
    } else if (!strcmp(symbol, "coreclr_shutdown_2")){
        *fptr = (void*)coreclr_shutdown_2;
        return true;
    } else if (!strcmp(symbol, "coreclr_set_error_writer")){
        *fptr = (void*)coreclr_set_error_writer;
        return true;
    }
#endif // !TARGET_WASMARCH

    pal::fprintf(stderr, W("Export '%s' not found.\n"), symbol);
    return false;
}

class logger_t final
{
    const char* _exePath;
    int _propertyCount;
    const char** _propertyKeys;
    const char** _propertyValues;
    const char* _managedAssembly;
    int _argc;
    const char** _argv;
public:
    logger_t(
        const char* exePath,
        int propertyCount, const char** propertyKeys, const char** propertyValues,
        const char* managedAssembly, int argc, const char** argv)
    : _exePath{ exePath }
    , _propertyCount{ propertyCount }
    , _propertyKeys{ propertyKeys }
    , _propertyValues{ propertyValues }
    , _managedAssembly{ managedAssembly }
    , _argc{ argc }
    , _argv{ argv }
    { }

    void dump_details(FILE* fd = stdout)
    {
        // Using std::fprintf since values have been converted to UTF-8.
        std::fprintf(fd, "Exe path: %s\n", _exePath);
        std::fprintf(fd, "Properties:\n");
        for (int i = 0; i < _propertyCount; ++i)
        {
            std::fprintf(fd, "    %s = %s\n", _propertyKeys[i], _propertyValues[i]);
        }

        std::fprintf(fd, "Managed assembly: %s\n", _managedAssembly);
        std::fprintf(fd, "Arguments (%d): ", _argc);
        for (int i = 0; i < _argc; ++i)
        {
            std::fprintf(fd, "%s ", _argv[i]);
        }
        std::fprintf(fd, "\n");
    }
};

// The current CoreCLR instance details.
static void* CurrentClrInstance;
static unsigned int CurrentAppDomainId;

static void log_error_info(const char* line)
{
    std::fprintf(stderr, "%s\n", line);
}

struct host_runtime_contract_assembly_path
{
    const char* directory;
    std::string file_name;
};

struct host_runtime_contract_context
{
    string_t entry_assembly_fullpath;
    std::vector<string_t> user_defined_keys;
    std::vector<string_t> user_defined_values;
    std::vector<const char*> assembly_names;
    std::unordered_set<std::string> assembly_directories;
    std::unordered_map<std::string, host_runtime_contract_assembly_path> assembly_paths;
};

size_t HOST_CONTRACT_CALLTYPE get_runtime_property(
    const char* key,
    char* value_buffer,
    size_t value_buffer_size,
    void* contract_context)
{
    const host_runtime_contract_context* context = static_cast<host_runtime_contract_context*>(contract_context);

    if (::strcmp(key, HOST_PROPERTY_ENTRY_ASSEMBLY_NAME) == 0)
    {
        // Compute the entry assembly name based on the entry assembly full path
        pal::string_t dir;
        pal::string_t file;
        pal::split_path_to_dir_filename(context->entry_assembly_fullpath, dir, file);
        file = file.substr(0, file.rfind(W('.')));

        pal::string_utf8_t file_utf8 = pal::convert_to_utf8(file.c_str());
        size_t len = file_utf8.size() + 1;
        if (value_buffer_size < len)
            return len;

        ::strncpy(value_buffer, file_utf8.c_str(), len - 1);
        value_buffer[len - 1] = '\0';
        return len;
    }

    // Look up user-defined properties passed to corerun via -p/--property.
    assert(context->user_defined_keys.size() == context->user_defined_values.size());
    pal::string_t key_native = pal::convert_from_utf8(key);
    for (size_t i = 0; i < context->user_defined_keys.size(); ++i)
    {
        if (context->user_defined_keys[i] == key_native)
        {
            pal::string_utf8_t value_utf8 = pal::convert_to_utf8(context->user_defined_values[i].c_str());
            size_t len = value_utf8.size() + 1;
            if (value_buffer_size < len)
                return len;

            ::strncpy(value_buffer, value_utf8.c_str(), len - 1);
            value_buffer[len - 1] = '\0';
            return len;
        }
    }

    return -1;
}

static bool HOST_CONTRACT_CALLTYPE get_assembly_names(
    const char* const** names,
    size_t* count,
    void* contract_context)
{
    if (names == nullptr || count == nullptr)
        return false;

    host_runtime_contract_context* context = static_cast<host_runtime_contract_context*>(contract_context);
    if (context->assembly_names.empty())
        return false;

    *names = context->assembly_names.data();
    *count = context->assembly_names.size();
    return true;
}

static bool HOST_CONTRACT_CALLTYPE resolve_assembly_to_path(
    const char* simple_name,
    const char** directory,
    const char** file_name,
    void* contract_context)
{
    if (directory == nullptr || file_name == nullptr)
        return false;

    host_runtime_contract_context* context = static_cast<host_runtime_contract_context*>(contract_context);
    std::unordered_map<std::string, host_runtime_contract_assembly_path>::const_iterator entry =
        context->assembly_paths.find(simple_name);
    if (entry == context->assembly_paths.end())
        return false;

    *directory = entry->second.directory;
    *file_name = entry->second.file_name.c_str();
    return true;
}

// Paths for external assembly probe
static char* s_core_libs_path = nullptr;
static char* s_core_root_path = nullptr;
#ifdef TARGET_BROWSER
static pal::string_utf8_t s_app_path;
#endif // TARGET_BROWSER

#ifdef TARGET_BROWSER
extern "C" bool BrowserHost_ExternalAssemblyProbe(const char* pathPtr, /*out*/ void **outDataStartPtr, /*out*/ int64_t* outSize);
#endif // TARGET_BROWSER

#include "wasi_r2r_probe.hpp"

static bool HOST_CONTRACT_CALLTYPE get_native_code_data(
    const host_runtime_contract_native_code_context* context,
    host_runtime_contract_native_code_data* data)
{
#if !defined(TARGET_WINDOWS) && !defined(TARGET_OSX)
    // Platform-native R2R is only supported on Windows and macOS
    return false;
#else
    if (context == nullptr || data == nullptr)
        return false;

    const char* assembly_path = context->assembly_path;
    const char* owner_name = context->owner_composite_name;

    if (assembly_path == nullptr || owner_name == nullptr)
        return false;

    // Look for native library next to the assembly
    pal::string_t native_image_path;
    {
        pal::string_t file;
        pal::split_path_to_dir_filename(pal::convert_from_utf8(assembly_path), native_image_path, file);
        pal::ensure_trailing_delimiter(native_image_path);
    }
    native_image_path.append(pal::convert_from_utf8(owner_name));

    pal::mod_t native_image;
    if (!pal::try_load_library(native_image_path, native_image))
        return false;

    // Get the R2R header export
    void* header_ptr = pal::get_module_symbol(native_image, "RTR_HEADER");
    if (header_ptr == nullptr)
        return false;

    // Get module information (base address and size)
    void* base_address = pal::get_image_base(native_image, header_ptr);
    if (base_address == nullptr)
        return false;

    size_t image_size = pal::get_image_size(base_address);
    if (image_size == 0)
        return false;

    data->size = sizeof(host_runtime_contract_native_code_data);
    data->r2r_header_ptr = header_ptr;
    data->image_size = image_size;
    data->image_base = base_address;
    return true;
#endif // TARGET_WINDOWS || TARGET_OSX
}

static bool HOST_CONTRACT_CALLTYPE external_assembly_probe(
    const char* path,
    void** data_start,
    int64_t* size)
{
#ifdef TARGET_BROWSER
    if (BrowserHost_ExternalAssemblyProbe(path, data_start, size))
        return true;
#endif // TARGET_BROWSER

    // Get just the file name
    const char* name = path;
    const char* pos = strrchr(name, '/');
    if (pos != NULL)
        name = pos + 1;

#ifdef TARGET_WASI
    const char* const r2r_dirs[] = { s_core_libs_path, s_core_root_path };
    if (wasi_r2r::WasiStaticR2RProbe(name, r2r_dirs, 2, data_start, size))
        return true;
#endif // TARGET_WASI

    // Try to map the file from our known app assembly paths
    const char* const probe_dirs[] = {
        s_core_libs_path,
        s_core_root_path,
#ifdef TARGET_BROWSER
        s_app_path.c_str(),
#endif // TARGET_BROWSER
    };
    for (const char* dir : probe_dirs)
    {
        if (dir == nullptr || *dir == '\0')
            continue;

        std::string full_path = dir;
        assert(full_path.back() == pal::dir_delim);
        full_path.append(name);
#ifdef TARGET_BROWSER
        if (BrowserHost_ExternalAssemblyProbe(full_path.c_str(), data_start, size))
            return true;
#endif // TARGET_BROWSER
        if (pal::try_map_file_readonly(full_path.c_str(), data_start, size))
            return true;
    }

    return false;
}

extern "C" int corerun_shutdown(int exit_code);
static pal::mod_t coreclr_mod;

static int run(const configuration& config)
{
    platform_specific_actions actions;

    // Check if debugger attach scenario was requested.
    if (config.wait_to_debug)
        wait_for_debugger();

    config.dotenv_configuration.load_into_current_process();

    string_t exe_path = pal::get_exe_path();

    // Determine the managed application's path.
    string_t app_path;
    {
        string_t file;
        pal::split_path_to_dir_filename(config.entry_assembly_fullpath, app_path, file);
        pal::ensure_trailing_delimiter(app_path);
    }

    // Accumulate path for native search path.
    pal::stringstream_t native_search_dirs;
    native_search_dirs << app_path << pal::env_path_delim;

    // CORE_LIBRARIES
    string_t core_libs = pal::getenv(envvar::coreLibraries);
    if (!core_libs.empty() && core_libs != app_path)
    {
        pal::ensure_trailing_delimiter(core_libs);
        native_search_dirs << core_libs << pal::env_path_delim;
    }

    // Determine CORE_ROOT.
    // Check if the path is user supplied and if not try
    // the CORE_ROOT environment variable.
    string_t core_root = !config.clr_path.empty()
        ? config.clr_path
        : pal::getenv(envvar::coreRoot);

    // If CORE_ROOT wasn't supplied use the exe binary path, otherwise
    // ensure path is valid and add to native search path.
    if (core_root.empty())
    {
        string_t file;
        pal::split_path_to_dir_filename(exe_path, core_root, file);
        pal::ensure_trailing_delimiter(core_root);
    }
    else
    {
        pal::ensure_trailing_delimiter(core_root);
        native_search_dirs << core_root << pal::env_path_delim;
    }

    std::unordered_map<string_t, string_t> tpa;
    string_t tpa_property;
    string_t app_assemblies_env = pal::getenv(envvar::appAssemblies);
    bool use_tpa_callbacks = app_assemblies_env.empty() || app_assemblies_env == W("CALLBACK");
    bool use_external_assembly_probe = false;
#ifdef TARGET_BROWSER
    use_external_assembly_probe = true;
    use_tpa_callbacks = false;
    // Install bundles even when the caller provides its own TPA list.
    std::unordered_map<string_t, string_t> bundled_app_assemblies;
    add_bundled_assemblies(bundled_app_assemblies, app_path);
    add_bundled_assemblies(bundled_app_assemblies, core_libs);
    add_bundled_assemblies(bundled_app_assemblies, core_root);
#endif // TARGET_BROWSER
    if (use_tpa_callbacks)
    {
        tpa = build_tpa(core_root, core_libs);
    }
    else if (app_assemblies_env.empty() || app_assemblies_env == W("PROPERTY"))
    {
        // Use the TRUSTED_PLATFORM_ASSEMBLIES property to pass the app assemblies to the runtime.
        pal::stringstream_t tpa_list;
        auto tpa_entries = build_tpa(core_root, core_libs);
#ifdef TARGET_BROWSER
        add_bundled_assemblies(tpa_entries, app_path);
#endif
        for (const std::pair<const string_t, string_t>& entry : tpa_entries)
            tpa_list << entry.second << pal::env_path_delim;

        tpa_property = tpa_list.str();
    }
    else if (app_assemblies_env == W("EXTERNAL"))
    {
        // Use the external assembly probe to load assemblies from the app assembly paths.
        use_external_assembly_probe = true;
    }
    else if (!app_assemblies_env.empty())
    {
        tpa_property = std::move(app_assemblies_env);
    }

    if (use_external_assembly_probe)
    {
#ifdef TARGET_BROWSER
        s_app_path = pal::convert_to_utf8(app_path.c_str());
#endif // TARGET_BROWSER

        if (!core_libs.empty())
        {
            pal::string_utf8_t core_libs_utf8 = pal::convert_to_utf8(core_libs.c_str());
            s_core_libs_path = (char*)::malloc(core_libs_utf8.length() + 1);
            ::strcpy(s_core_libs_path, core_libs_utf8.c_str());
        }

        if (!core_root.empty())
        {
            pal::string_utf8_t core_root_utf8 = pal::convert_to_utf8(core_root.c_str());
            s_core_root_path = (char*)::malloc(core_root_utf8.length() + 1);
            ::strcpy(s_core_root_path, core_root_utf8.c_str());
        }
    }

    {
        // Load hostpolicy if requested.
        string_t mock_hostpolicy = pal::getenv(envvar::mockHostPolicy);
        if (!mock_hostpolicy.empty()
            && !pal::try_load_hostpolicy(mock_hostpolicy))
        {
            return -1;
        }
    }

    actions.before_coreclr_load();

    // Attempt to load CoreCLR.
    if (!pal::try_load_coreclr(core_root, coreclr_mod))
    {
        return -1;
    }

    // Get CoreCLR exports
    coreclr_initialize_ptr coreclr_init_func = nullptr;
    coreclr_execute_assembly_ptr coreclr_execute_func = nullptr;
    coreclr_set_error_writer_ptr coreclr_set_error_writer_func = nullptr;
    coreclr_shutdown_2_ptr coreclr_shutdown2_func = nullptr;
    if (!try_get_export(coreclr_mod, "coreclr_initialize", (void**)&coreclr_init_func)
        || !try_get_export(coreclr_mod, "coreclr_execute_assembly", (void**)&coreclr_execute_func)
        || !try_get_export(coreclr_mod, "coreclr_shutdown_2", (void**)&coreclr_shutdown2_func))
    {
        return -1;
    }

    // The coreclr_set_error_writer is optional
    (void)try_get_export(coreclr_mod, "coreclr_set_error_writer", (void**)&coreclr_set_error_writer_func);

    // Construct CoreCLR properties.
    pal::string_utf8_t tpa_property_utf8 = pal::convert_to_utf8(tpa_property.c_str());
    pal::string_utf8_t app_path_utf8 = pal::convert_to_utf8(app_path.c_str());
    pal::string_utf8_t native_search_dirs_utf8 = pal::convert_to_utf8(native_search_dirs.str().c_str());

    std::vector<pal::string_utf8_t> user_defined_keys_utf8;
    std::vector<pal::string_utf8_t> user_defined_values_utf8;
    for (const string_t& str : config.user_defined_keys)
        user_defined_keys_utf8.push_back(pal::convert_to_utf8(str.c_str()));
    for (const string_t& str : config.user_defined_values)
        user_defined_values_utf8.push_back(pal::convert_to_utf8(str.c_str()));

    // Set base initialization properties.
    std::vector<const char*> propertyKeys;
    std::vector<const char*> propertyValues;

    if (!use_tpa_callbacks)
    {
        // TRUSTED_PLATFORM_ASSEMBLIES
        // - The list of complete paths to each of the fully trusted assemblies
        propertyKeys.push_back(HOST_PROPERTY_TRUSTED_PLATFORM_ASSEMBLIES);
        propertyValues.push_back(tpa_property_utf8.c_str());
    }

    // APP_PATHS
    // - The list of paths which will be probed by the assembly loader
    propertyKeys.push_back("APP_PATHS");
    propertyValues.push_back(app_path_utf8.c_str());

    // NATIVE_DLL_SEARCH_DIRECTORIES
    // - The list of paths that will be probed for native DLLs called by PInvoke
    propertyKeys.push_back("NATIVE_DLL_SEARCH_DIRECTORIES");
    propertyValues.push_back(native_search_dirs_utf8.c_str());

    // Sanity check before adding user-defined properties
    assert(propertyKeys.size() == propertyValues.size());

    // Insert user defined properties
    for (const pal::string_utf8_t& str : user_defined_keys_utf8)
        propertyKeys.push_back(str.c_str());
    for (const pal::string_utf8_t& str : user_defined_values_utf8)
        propertyValues.push_back(str.c_str());

    // The runtime can call back into the contract from any thread until the process exits, including
    // after this function returns, so the contract state is intentionally never freed.
    host_runtime_contract_context& contract_context = *new host_runtime_contract_context{
        config.entry_assembly_fullpath, config.user_defined_keys, config.user_defined_values };
    if (use_tpa_callbacks)
    {
        contract_context.assembly_names.reserve(tpa.size());
        contract_context.assembly_directories.reserve(tpa.size());
        contract_context.assembly_paths.reserve(tpa.size());
        for (const std::pair<const string_t, string_t>& entry : tpa)
        {
            string_t directory;
            string_t file_name;
            pal::split_path_to_dir_filename(entry.second, directory, file_name);
            pal::ensure_trailing_delimiter(directory);

            pal::string_utf8_t name = pal::convert_to_utf8(entry.first.c_str());
            pal::string_utf8_t directory_utf8 = pal::convert_to_utf8(directory.c_str());
            pal::string_utf8_t file_name_utf8 = pal::convert_to_utf8(file_name.c_str());
            std::pair<std::unordered_set<std::string>::iterator, bool> directory_result =
                contract_context.assembly_directories.emplace(directory_utf8.c_str());
            host_runtime_contract_assembly_path path{
                directory_result.first->c_str(),
                file_name_utf8.c_str()
            };
            std::pair<std::unordered_map<std::string, host_runtime_contract_assembly_path>::iterator, bool> result =
                contract_context.assembly_paths.emplace(name.c_str(), std::move(path));
            if (result.second)
                contract_context.assembly_names.push_back(result.first->first.c_str());
        }

        tpa = {};
    }

    host_runtime_contract host_contract = {
        sizeof(host_runtime_contract),
        &contract_context,
        &get_runtime_property,
        nullptr,
        nullptr,
        use_external_assembly_probe ? &external_assembly_probe : nullptr,
        pal::getenv(envvar::platformNativeR2R) == W("1") ? &get_native_code_data : nullptr,
        &get_assembly_names,
        &resolve_assembly_to_path };
    propertyKeys.push_back(HOST_PROPERTY_RUNTIME_CONTRACT);
    std::stringstream ss;
    ss << "0x" << std::hex << (size_t)(&host_contract);
    pal::string_utf8_t contract_str = ss.str();
    propertyValues.push_back(contract_str.c_str());

    assert(propertyKeys.size() == propertyValues.size());
    int propertyCount = (int)propertyKeys.size();

    // Construct arguments
    pal::string_utf8_t exe_path_utf8 = pal::convert_to_utf8(exe_path.c_str());
    std::vector<pal::string_utf8_t> argv_lifetime;
    pal::malloc_ptr<const char*> argv_utf8{ pal::convert_argv_to_utf8(config.entry_assembly_argc, config.entry_assembly_argv, argv_lifetime) };
    pal::string_utf8_t entry_assembly_utf8 = pal::convert_to_utf8(config.entry_assembly_fullpath.c_str());

    logger_t logger{
        exe_path_utf8.c_str(),
        propertyCount, propertyKeys.data(), propertyValues.data(),
        entry_assembly_utf8.c_str(), config.entry_assembly_argc, argv_utf8.get() };

    if (coreclr_set_error_writer_func != nullptr)
    {
        coreclr_set_error_writer_func(log_error_info);
    }

#ifdef TARGET_WASMARCH
    // install the pinvoke override callback to resolve p/invokes to statically linked libraries
    add_pinvoke_override();
#endif // TARGET_WASMARCH

    int result;
    result = coreclr_init_func(
        exe_path_utf8.c_str(),
        "corerun",
        propertyCount,
        propertyKeys.data(),
        propertyValues.data(),
        &CurrentClrInstance,
        &CurrentAppDomainId);
    if (FAILED(result))
    {
        pal::fprintf(stderr, W("BEGIN: coreclr_initialize failed - Error: 0x%08x\n"), result);
        logger.dump_details();
        pal::fprintf(stderr, W("END: coreclr_initialize failed - Error: 0x%08x\n"), result);
        return -1;
    }

    if (coreclr_set_error_writer_func != nullptr)
    {
        coreclr_set_error_writer_func(nullptr);
    }

    int exit_code;
    {
        actions.before_execute_assembly(config.entry_assembly_fullpath);

        result = coreclr_execute_func(
            CurrentClrInstance,
            CurrentAppDomainId,
            config.entry_assembly_argc,
            argv_utf8.get(),
            entry_assembly_utf8.c_str(),
            (uint32_t*)&exit_code);
        if (FAILED(result))
        {
            pal::fprintf(stderr, W("BEGIN: coreclr_execute_assembly failed - Error: 0x%08x\n"), result);
            logger.dump_details();
            pal::fprintf(stderr, W("END: coreclr_execute_assembly failed - Error: 0x%08x\n"), result);
            return -1;
        }

        actions.after_execute_assembly();
    }

#if defined(TARGET_BROWSER) && defined(FEATURE_MULTITHREADING)
    if (corerun_is_proxied_main())
    {
        // Emscripten exits when this worker returns. Wait for the real result of async Main.
        bool use_latched_exit_code;
        {
            std::unique_lock lock(s_managed_main_mutex);
            s_managed_main_completed.wait(lock, [] { return s_managed_main_has_result; });
            exit_code = s_managed_main_result;
            use_latched_exit_code = s_use_latched_exit_code;
        }
        // A foreground thread can update Environment.ExitCode after synchronous Main returns.
        int latched_exit_code = CoreCLR_WaitForForegroundThreads();
        return use_latched_exit_code ? latched_exit_code : exit_code;
    }
#endif

#ifdef TARGET_BROWSER
    // in NodeJS/Browser this is not really end of the process, JS keeps running.
    // We want to keep the CoreCLR runtime alive to be able to process async work
    // The NodeJS process is kept alive by pending async work via safeSetTimeout() -> runtimeKeepalivePush()
    // The actual exit code would be set by SystemJS_ResolveMainPromise if the managed Main() is async.
    // Or in Module.onExit handler when  managed Main() is synchronous.
    return exit_code;
#else // TARGET_BROWSER
    int final_exit_code = corerun_shutdown(exit_code);
    return final_exit_code;
#endif // TARGET_BROWSER
}

extern "C" int corerun_shutdown(int exit_code)
{
    coreclr_shutdown_2_ptr coreclr_shutdown2_func = nullptr;
    if (!try_get_export(coreclr_mod, "coreclr_shutdown_2", (void**)&coreclr_shutdown2_func))
    {
        return -1;
    }

    int latched_exit_code = 0;
    int result = coreclr_shutdown2_func(CurrentClrInstance, CurrentAppDomainId, &latched_exit_code);
    if (FAILED(result))
    {
        pal::fprintf(stderr, W("coreclr_shutdown_2 failed - Error: 0x%08x\n"), result);
        exit_code = -1;
    }

    if (exit_code != -1)
        exit_code = latched_exit_code;

    ::free((void*)s_core_libs_path);
    ::free((void*)s_core_root_path);
    return exit_code;
}

// Display the command line options
static void display_usage()
{
    pal::fprintf(
        stderr,
        W("USAGE: corerun [OPTIONS] assembly [ARGUMENTS]\n")
        W("\n")
        W("Execute the managed assembly with the passed in arguments\n")
        W("\n")
        W("Options:\n")
        W("  -c, --clr-path - path to CoreCLR binary and managed CLR assemblies.\n")
        W("  -p, --property - Property to pass to runtime during initialization.\n")
        W("                   If a property value contains spaces, quote the entire argument.\n")
        W("                   May be supplied multiple times. Format: <key>=<value>.\n")
        W("  -l, --preload - path to shared library to load before loading the CLR.\n")
        W("  -d, --debug - causes corerun to wait for a debugger to attach before executing.\n")
        W("  -e, --env - path to a .env file with environment variables that corerun should set.\n")
        W("  -?, -h, --help - show this help.\n")
        W("\n")
        W("The runtime binary is searched for in --clr-path, CORE_ROOT environment variable, then\n")
        W("in the directory the corerun binary is located.\n")
        W("\n")
        W("Example:\n")
        W("Wait for a debugger to attach, provide 2 additional properties for .NET\n")
        W("runtime initialization, and pass an argument to the HelloWorld.dll assembly.\n")
        W("  corerun -d -p System.GC.Concurrent=true -p \"FancyProp=/usr/first last/root\" HelloWorld.dll arg1\n")
        );
}

#ifdef TARGET_BROWSER
static bool try_get_entry_assembly_path(const string_t& input, string_t& path)
{
    char_t resolved[PATH_MAX];
    if (::realpath(input.c_str(), resolved) != nullptr)
    {
        path.assign(resolved);
        return true;
    }

    // A bundle-only entry assembly has no file to resolve, but its parent directory exists.
    if (errno == ENOENT && !input.empty() && input.back() != pal::dir_delim)
    {
        size_t separator = input.find_last_of(pal::dir_delim);
        size_t filename_start = separator == string_t::npos ? 0 : separator + 1;
        string_t parent = filename_start == 0 ? W(".") : input.substr(0, filename_start);
        if (::realpath(parent.c_str(), resolved) != nullptr)
        {
            path.assign(resolved);
            pal::ensure_trailing_delimiter(path);
            path.append(input, filename_start, string_t::npos);
            return true;
        }
    }

    pal::fprintf(stderr, W("Could not resolve entry assembly path '%s': %s\n"), input.c_str(), ::strerror(errno));
    return false;
}
#endif // TARGET_BROWSER

// Parse the command line arguments
static bool parse_args(
    const int argc,
    const char_t* argv[],
    configuration& config)
{
    // The command line must contain at least the current exe name and the managed assembly path.
    if (argc < 2)
    {
        display_usage();
        return false;
    }

    for (int i = 1; i < argc; i++)
    {
        bool is_option = pal::is_cli_option(argv[i][0]);

        // First argument that is not an option is the managed assembly to execute.
        if (!is_option)
        {
#ifdef TARGET_BROWSER
            if (!try_get_entry_assembly_path(argv[i], config.entry_assembly_fullpath))
                return false;
#else
            config.entry_assembly_fullpath = pal::get_absolute_path(argv[i]);
#endif // TARGET_BROWSER
            i++; // Move to next argument.

            config.entry_assembly_argc = argc - i;
            config.entry_assembly_argv = (const char_t**)::malloc(config.entry_assembly_argc * sizeof(const char_t*));
            assert(config.entry_assembly_argv != nullptr);
            for (int c = 0; c < config.entry_assembly_argc; ++c)
            {
                config.entry_assembly_argv[c] = pal::strdup(argv[i + c]);
            }

            // Successfully parsed arguments.
            return true;
        }

        const char_t* arg = argv[i];
        size_t arg_len = pal::strlen(arg);
        if (arg_len == 1)
        {
            pal::fprintf(stderr, W("Option %s: invalid form\n"), arg);
            break; // Invalid option
        }

        const char_t* option = arg + 1;
        if (option[0] == W('-')) // Handle double '--'
            option++;

        // Path to core_root
        if (pal::strcmp(option, W("c")) == 0 || (pal::strcmp(option, W("clr-path")) == 0))
        {
            i++;
            if (i < argc)
            {
                config.clr_path = argv[i];
            }
            else
            {
                pal::fprintf(stderr, W("Option %s: missing path\n"), arg);
                break;
            }
        }
        else if (pal::strcmp(option, W("p")) == 0 || (pal::strcmp(option, W("property")) == 0))
        {
            i++;
            if (i >= argc)
            {
                pal::fprintf(stderr, W("Option %s: missing property\n"), arg);
                break;
            }

            string_t prop = argv[i];
            size_t delim_maybe = prop.find(W('='));
            if (delim_maybe == string_t::npos)
            {
                pal::fprintf(stderr, W("Option %s: '%s' missing property value\n"), arg, prop.c_str());
                break;
            }

            string_t key = prop.substr(0, delim_maybe);
            string_t value = prop.substr(delim_maybe + 1);
            config.user_defined_keys.push_back(std::move(key));
            config.user_defined_values.push_back(std::move(value));
        }
        else if (pal::strcmp(option, W("l")) == 0 || (pal::strcmp(option, W("preload")) == 0))
        {
            i++;
            if (i >= argc)
            {
                pal::fprintf(stderr, W("Option %s: missing shared library path\n"), arg);
                break;
            }

            string_t library = argv[i];
            pal::mod_t hMod;
            if (!pal::try_load_library(library, hMod))
            {
                break;
            }
        }
        else if (pal::strcmp(option, W("d")) == 0 || (pal::strcmp(option, W("debug")) == 0))
        {
            config.wait_to_debug = true;
        }
        else if (pal::strcmp(option, W("st")) == 0)
        {
            config.self_test = true;
            return true;
        }
        else if (pal::strcmp(option, W("e")) == 0 || (pal::strcmp(option, W("env")) == 0))
        {
            i++;
            if (i >= argc)
            {
                pal::fprintf(stderr, W("Option %s: missing .env file path\n"), arg);
                break;
            }

            std::ifstream dotenvFile{ pal::convert_to_utf8(argv[i]) };
            config.dotenv_configuration = dotenv{ pal::string_t{ argv[i] }, dotenvFile};
        }
        else if ((pal::strcmp(option, W("?")) == 0 || (pal::strcmp(option, W("h")) == 0 || (pal::strcmp(option, W("help")) == 0))))
        {
            display_usage();
            break;
        }
        else
        {
            pal::fprintf(stderr, W("Unknown option %s\n"), arg);
            break;
        }
    }

    return false;
}

// Forward declaration for self testing method.
static int self_test();

//
// Entry points
//

int MAIN(const int argc, const char_t* argv[])
{
    configuration config{};
    if (!parse_args(argc, argv, config))
        return EXIT_FAILURE;

    if (config.self_test)
        return self_test();

    int exit_code = run(config);
#ifdef TARGET_WASI
    // Returning from main only reports success/failure through wasi:cli/run.
    // exit() reports the actual code through wasi:cli/exit's exit-with-code.
    exit(exit_code);
#else
    return exit_code;
#endif
}

extern "C" DLL_EXPORT HRESULT CDECL GetCurrentClrDetails(void** clrInstance, unsigned int* appDomainId)
{
    assert(clrInstance != nullptr && appDomainId != nullptr);
    *clrInstance = CurrentClrInstance;
    *appDomainId = CurrentAppDomainId;
    return S_OK;
}

//
// Self testing for corerun.
//

#define THROW_IF_FALSE(stmt) if (!(stmt)) throw W(#stmt);
#define THROW_IF_TRUE(stmt) if (stmt) throw W(#stmt);
static int self_test()
{
    try
    {
        {
            configuration config{};
            const char_t* args[] = { W(""), W("-d"), W("foo") };
            THROW_IF_FALSE(parse_args(3, args, config));
            THROW_IF_FALSE(config.wait_to_debug);
            THROW_IF_FALSE(config.clr_path.empty());
            THROW_IF_FALSE(!config.entry_assembly_fullpath.empty());
            THROW_IF_FALSE(config.entry_assembly_argc == 0);
        }
        {
            configuration config{};
            const char_t* args[] = { W(""), W("-d"), W("foo"), W("1"), W("2"), W("3") };
            THROW_IF_FALSE(parse_args(6, args, config));
            THROW_IF_FALSE(config.wait_to_debug);
            THROW_IF_FALSE(!config.entry_assembly_fullpath.empty());
            THROW_IF_FALSE(config.entry_assembly_argc == 3);
        }
        {
            configuration config{};
            const char_t* args[] = { W(""), W("--clr-path"), W("path"), W("foo"), W("1") };
            THROW_IF_FALSE(parse_args(5, args, config));
            THROW_IF_FALSE(!config.wait_to_debug);
            THROW_IF_FALSE(config.clr_path == W("path"));
            THROW_IF_FALSE(!config.entry_assembly_fullpath.empty());
            THROW_IF_FALSE(config.entry_assembly_argc == 1);
        }
#ifdef TARGET_BROWSER
        {
            char_t working_directory[PATH_MAX];
            THROW_IF_FALSE(::realpath(W("."), working_directory) != nullptr);
            string_t expected(working_directory);
            pal::ensure_trailing_delimiter(expected);
            expected.append(W("corerun-self-test-bundle-only.dll"));
            THROW_IF_FALSE(::access(expected.c_str(), F_OK) == -1 && errno == ENOENT);

            for (const char_t* entry : { W("corerun-self-test-bundle-only.dll"), W("./corerun-self-test-bundle-only.dll") })
            {
                configuration config{};
                const char_t* args[] = { W(""), entry };
                THROW_IF_FALSE(parse_args(2, args, config));
                THROW_IF_FALSE(config.entry_assembly_fullpath == expected);
            }
        }
#endif // TARGET_BROWSER
        {
            configuration config{};
            const char_t* args[] = { W(""), W("-p"), W("invalid"), W("foo") };
            THROW_IF_TRUE(parse_args(4, args, config));
        }
        {
            configuration config{};
            const char_t* args[] = { W(""), W("-p"), W("empty="), W("foo") };
            THROW_IF_FALSE(parse_args(4, args, config));
            THROW_IF_FALSE(config.user_defined_keys.size() == 1);
            THROW_IF_FALSE(config.user_defined_values.size() == 1);
            THROW_IF_FALSE(!config.entry_assembly_fullpath.empty());
        }
        {
            configuration config{};
            const char_t* args[] = { W(""), W("-p"), W("one=1"), W("foo") };
            THROW_IF_FALSE(parse_args(4, args, config));
            THROW_IF_FALSE(config.user_defined_keys.size() == 1);
            THROW_IF_FALSE(config.user_defined_values.size() == 1);
            THROW_IF_FALSE(!config.entry_assembly_fullpath.empty());
        }
        {
            configuration config{};
            const char_t* args[] = { W(""), W("-p"), W("one=1"), W("--property"), W("System.GC.Concurrent=true"), W("foo") };
            THROW_IF_FALSE(parse_args(6, args, config));
            THROW_IF_FALSE(config.user_defined_keys.size() == 2);
            THROW_IF_FALSE(config.user_defined_values.size() == 2);
            THROW_IF_FALSE(!config.entry_assembly_fullpath.empty());
        }
        {
            string_t path;
            path = W("path");
            pal::ensure_trailing_delimiter(path);
            THROW_IF_FALSE(path.back() == pal::dir_delim);
            path = W("");
            pal::ensure_trailing_delimiter(path);
            THROW_IF_FALSE(path.back() == pal::dir_delim);
            path = W("\\");
            pal::ensure_trailing_delimiter(path);
            THROW_IF_FALSE(path.back() == pal::dir_delim || path.length() == 1);
            path = W("/");
            pal::ensure_trailing_delimiter(path);
            THROW_IF_FALSE(path.back() == pal::dir_delim || path.length() == 1);
        }
        {
            THROW_IF_FALSE(!pal::string_ends_with(W(""), W(".cd")));
            THROW_IF_FALSE(pal::string_ends_with(W("ab.cd"), W(".cd")));
            THROW_IF_FALSE(!pal::string_ends_with(W("ab.cd"), W(".cde")));
            THROW_IF_FALSE(!pal::string_ends_with(W("ab.cd"), W("ab.cde")));
        }
        {
            dotenv::self_test();
        }
    }
    catch (const char_t msg[])
    {
        pal::fprintf(stderr, W("Fail: %s\n"), msg);
        return EXIT_FAILURE;
    }

    pal::fprintf(stdout, W("Self-test passed.\n"));
    return EXIT_SUCCESS;
}
