// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "createdump.h"
#include "minipal/time.h"

uint64_t g_ticksPerMS = 0;
uint64_t g_startTime = 0;

void print_trace_timestamp()
{
    fprintf(g_stdout, "%08" PRIx64 " ", minipal_hires_ticks() / g_ticksPerMS);
}

bool GetDefaultDumpPath(char* buffer, size_t bufferSize)
{
#ifdef HOST_WINDOWS
    if (bufferSize > MAXDWORD || GetTempPathWrapper(static_cast<DWORD>(bufferSize), buffer) == 0)
    {
        printf_error("GetTempPath failed\n");
        return false;
    }
#else
    const char* tmpDir = getenv("TMPDIR");
    if (tmpDir == nullptr || tmpDir[0] == '\0')
    {
        tmpDir = "/tmp/";
    }
    const char* slash = (tmpDir[strlen(tmpDir) - 1] == '/') ? "" : "/";
    int len = snprintf(buffer, bufferSize, "%s%s", tmpDir, slash);
    if (len < 0 || static_cast<size_t>(len) >= bufferSize)
    {
        printf_error("TMPDIR is too long\n");
        return false;
    }
#endif
    int exitCode = strcat_s(buffer, bufferSize, DEFAULT_DUMP_TEMPLATE);
    if (exitCode != 0)
    {
        printf_error("strcat_s failed (%d)", exitCode);
        return false;
    }
    return true;
}

//
// Common entry point
//
int createdump_main(const int argc, const char* argv[])
{
#ifdef HOST_UNIX
    CLRConfigNoCache waitForAttach = CLRConfigNoCache::Get("CreateDumpWaitForAttach", /*noprefix*/ false, &getenv);
    DWORD value = 0;
    if (waitForAttach.IsSet() && waitForAttach.TryAsInteger(10, value) && value == 1)
    {
        fprintf(stderr, "[createdump] waiting for attach %u: ", getpid());
        fgetc(stdin);
    }
#endif

    CreateDumpOptions options;
    int exitCode = ParseCreateDumpOptions(argc, (char**)argv, &options);
    if (exitCode != 0)
    {
        return exitCode;
    }

#ifdef __APPLE__
    CLRConfigNoCache trimSharedCache = CLRConfigNoCache::Get("CreateDumpTrimSharedCache", /*noprefix*/ false, &getenv);
    DWORD trimValue = 0;
    if (trimSharedCache.IsSet() && trimSharedCache.TryAsInteger(10, trimValue) && trimValue == 1)
    {
        options.TrimSharedCache = true;
    }
#endif

    g_ticksPerMS = minipal_hires_tick_frequency() / 1000UL;
    g_startTime = minipal_hires_ticks();
    TRACE("TickFrequency: %" PRIu64 " ticks per ms\n", g_ticksPerMS);

    char defaultDumpPath[MAX_LONGPATH];
    if (options.DumpPathTemplate == nullptr)
    {
        if (!GetDefaultDumpPath(defaultDumpPath, MAX_LONGPATH))
        {
            printf_error("Could not get default dump path\n");
            return -1;
        }
        options.DumpPathTemplate = defaultDumpPath;
    }

    if (CreateDump(options))
    {
        printf_status("Dump successfully written in %" PRIu64 "ms\n", (minipal_hires_ticks() - g_startTime) / g_ticksPerMS);
    }
    else
    {
        printf_error("Failure took %" PRIu64 "ms\n", (minipal_hires_ticks() - g_startTime) / g_ticksPerMS);
        exitCode = -1;
    }

    fflush(stderr);
    fflush(g_stdout);

    if (g_logfile != nullptr)
    {
        fflush(g_logfile);
        fclose(g_logfile);
    }
    return exitCode;
}

MINIDUMP_TYPE
GetMiniDumpType(DumpType dumpType)
{
    switch (dumpType)
    {
        case DumpType::Mini:
            return (MINIDUMP_TYPE)(MiniDumpNormal |
                                   MiniDumpWithDataSegs |
                                   MiniDumpWithHandleData |
                                   MiniDumpWithThreadInfo);
        case DumpType::Heap:
            return (MINIDUMP_TYPE)(MiniDumpWithPrivateReadWriteMemory |
                                   MiniDumpWithDataSegs |
                                   MiniDumpWithHandleData |
                                   MiniDumpWithUnloadedModules |
                                   MiniDumpWithFullMemoryInfo |
                                   MiniDumpWithThreadInfo |
                                   MiniDumpWithTokenInformation);
        case DumpType::Triage:
            return (MINIDUMP_TYPE)(MiniDumpFilterTriage |
                                   MiniDumpIgnoreInaccessibleMemory |
                                   MiniDumpWithoutOptionalData |
                                   MiniDumpWithProcessThreadData |
                                   MiniDumpFilterModulePaths |
                                   MiniDumpWithUnloadedModules |
                                   MiniDumpFilterMemory |
                                   MiniDumpWithHandleData);
        case DumpType::Full:
        default:
            return (MINIDUMP_TYPE)(MiniDumpWithFullMemory |
                                   MiniDumpWithDataSegs |
                                   MiniDumpWithHandleData |
                                   MiniDumpWithUnloadedModules |
                                   MiniDumpWithFullMemoryInfo |
                                   MiniDumpWithThreadInfo |
                                   MiniDumpWithTokenInformation);
    }
}

#ifdef HOST_UNIX

void
CrashInfo::Trace(const char* format, ...)
{
    if (g_diagnostics)
    {
        va_list args;
        va_start(args, format);
        trace_prefix(format, args);
        va_end(args);
    }
}

void
CrashInfo::TraceVerbose(const char* format, ...)
{
    if (g_diagnosticsVerbose)
    {
        va_list args;
        va_start(args, format);
        trace_prefix(format, args);
        va_end(args);
    }
}

void initialize_static_createdump()
{
    PAL_SetCreateDumpCallback(createdump_main);
}

#endif // HOST_UNIX
