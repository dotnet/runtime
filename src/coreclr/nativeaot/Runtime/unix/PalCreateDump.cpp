// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include <stdlib.h>
#include <stdint.h>
#include <string.h>
#include <sal.h>
#include "config.h"
#include "PalCreateDump.h"
#include <dlfcn.h>

#define _T(s) s
#include "RhConfig.h"

#include <minipal/crashdump.h>
#include <generatedumpflags.h>

void
PalCreateCrashDumpIfEnabled(int signal, siginfo_t* siginfo, void* context, void* exceptionRecord)
{
    minipal_crashdump_create_if_enabled(signal, siginfo, context, exceptionRecord, nullptr);
}

void
PalCreateCrashDumpIfEnabled()
{
    PalCreateCrashDumpIfEnabled(SIGABRT, nullptr, nullptr, nullptr);
}

void
PalCreateCrashDumpIfEnabled(void* pExceptionRecord)
{
    PalCreateCrashDumpIfEnabled(SIGABRT, nullptr, nullptr, pExceptionRecord);
}

bool
PalGenerateCoreDump(
    const char* dumpName,
    int dumpType,
    uint32_t flags,
    char* errorMessageBuffer,
    int cbErrorMessageBuffer)
{
    return minipal_crashdump_generate(dumpName, dumpType, flags, errorMessageBuffer, cbErrorMessageBuffer, nullptr);
}

/*++
Function
  PalCreateDumpInitialize()

Abstract
  Initialize the createdump launcher and, if enabled, the command line used
  when the process crashes. Doing all of this ahead of time so nothing is
  allocated or copied in abort/signal handler.

Return
  true - succeeds, false - fails

--*/
bool
PalCreateDumpInitialize()
{
#if !defined(HOST_MACCATALYST) && !defined(HOST_IOS) && !defined(HOST_TVOS) && !defined(HOST_WASMARCH)
    bool enabled = false;
    RhConfig::Environment::TryGetBooleanValue("DbgEnableMiniDump", &enabled);

    // Use the directory configured for the createdump tool, or else the directory of this module.
    char* dumpToolPath = nullptr;
    bool initialized;
    if (RhConfig::Environment::TryGetStringValue("DbgCreateDumpToolPath", &dumpToolPath))
    {
        initialized = minipal_crashdump_initialize(dumpToolPath, strlen(dumpToolPath), "--nativeaot");
        free(dumpToolPath);
    }
    else
    {
        Dl_info info;
        if (dladdr((void*)&PalCreateDumpInitialize, &info) == 0)
        {
            // The lookup fails in statically linked executables. Startup only depends on it when
            // crash dumps are enabled.
            return !enabled;
        }
        const char* last = strrchr(info.dli_fname, '/');
        size_t directoryLength = last != nullptr ? (size_t)(last - info.dli_fname + 1) : 0;
        initialized = minipal_crashdump_initialize(info.dli_fname, directoryLength, "--nativeaot");
    }
    if (!initialized)
    {
        return false;
    }

    if (enabled)
    {
        char* dumpName = nullptr;
        RhConfig::Environment::TryGetStringValue("DbgMiniDumpName", &dumpName);

        char* logFilePath = nullptr;
        RhConfig::Environment::TryGetStringValue("CreateDumpLogToFile", &logFilePath);

        uint64_t dumpType = DumpTypeUnknown;
        if (RhConfig::Environment::TryGetIntegerValue("DbgMiniDumpType", &dumpType, true))
        {
            if (dumpType <= DumpTypeUnknown || dumpType > DumpTypeMax)
            {
                dumpType = DumpTypeUnknown;
            }
        }
        uint32_t flags = GenerateDumpFlagsNone;
        bool value = false;
        if (RhConfig::Environment::TryGetBooleanValue("CreateDumpDiagnostics", &value) && value)
        {
            flags |= GenerateDumpFlagsLoggingEnabled;
        }
        if (RhConfig::Environment::TryGetBooleanValue("CreateDumpVerboseDiagnostics", &value) && value)
        {
            flags |= GenerateDumpFlagsVerboseLoggingEnabled;
        }
        if (RhConfig::Environment::TryGetBooleanValue("EnableCrashReport", &value) && value)
        {
            flags |= GenerateDumpFlagsCrashReportEnabled;
        }
        if (RhConfig::Environment::TryGetBooleanValue("EnableCrashReportOnly", &value) && value)
        {
            flags |= GenerateDumpFlagsCrashReportOnlyEnabled;
        }

        return minipal_crashdump_enable_on_crash(dumpName, logFilePath, (int)dumpType, flags);
    }
#endif // !defined(HOST_MACCATALYST) && !defined(HOST_IOS) && !defined(HOST_TVOS) && !defined(HOST_WASMARCH)

    return true;
}
