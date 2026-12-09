// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "minipalconfig.h"
#include "crashdump.h"
#include "thread.h"
#include <inc/generatedumpflags.h>

#include <assert.h>
#include <errno.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <unistd.h>

#if !defined(HOST_IOS) && !defined(HOST_TVOS) && !defined(HOST_MACCATALYST) && !defined(HOST_WASMARCH)
#define CRASHDUMP_SUPPORTED
#include <signal.h>
#include <sys/wait.h>
#if HAVE_PRCTL_H
#include <sys/prctl.h>
#endif
#endif

// Max number of entries if every createdump option and argument is passed.
#define MAX_ARGV_ENTRIES 32

static char* s_program = NULL;
static const char* s_hostArgument = NULL;

// The command line used on crash, built up front so that nothing is allocated in the crash path.
static const char* s_argvOnCrash[MAX_ARGV_ENTRIES] = { NULL };

bool minipal_crashdump_initialize(const char* directory, size_t directoryLength, const char* hostArgument)
{
    static const char DumpGeneratorName[] = "createdump";

    bool needsSlash = directoryLength > 0 && directory[directoryLength - 1] != '/';
    size_t programLength = directoryLength + (needsSlash ? 1 : 0) + sizeof(DumpGeneratorName);
    char* program = (char*)malloc(programLength);
    if (program == NULL)
    {
        return false;
    }

    memcpy(program, directory, directoryLength);
    if (needsSlash)
    {
        program[directoryLength++] = '/';
    }
    memcpy(program + directoryLength, DumpGeneratorName, sizeof(DumpGeneratorName));

    free(s_program);
    s_program = program;
    s_hostArgument = hostArgument;
    return true;
}

// Builds the createdump command line; returns the number of entries, excluding the terminating NULL.
static int BuildCommandLine(const char** argv, const char* dumpName, const char* logFilePath, int dumpType, uint32_t flags)
{
    int argc = 0;
    argv[argc++] = s_program;

    if (dumpName != NULL)
    {
        argv[argc++] = "--name";
        argv[argc++] = dumpName;
    }

    switch (dumpType)
    {
        case DumpTypeNormal:
            argv[argc++] = "--normal";
            break;
        case DumpTypeWithHeap:
            argv[argc++] = "--withheap";
            break;
        case DumpTypeTriage:
            argv[argc++] = "--triage";
            break;
        case DumpTypeFull:
            argv[argc++] = "--full";
            break;
        default:
            break;
    }

    if (flags & GenerateDumpFlagsLoggingEnabled)
    {
        argv[argc++] = "--diag";
    }

    if (flags & GenerateDumpFlagsVerboseLoggingEnabled)
    {
        argv[argc++] = "--verbose";
    }

    if (flags & GenerateDumpFlagsCrashReportEnabled)
    {
        argv[argc++] = "--crashreport";
    }

    if (flags & GenerateDumpFlagsCrashReportOnlyEnabled)
    {
        argv[argc++] = "--crashreportonly";
    }

    if (s_hostArgument != NULL)
    {
        argv[argc++] = s_hostArgument;
    }

    if (logFilePath != NULL)
    {
        argv[argc++] = "--logtofile";
        argv[argc++] = logFilePath;
    }

    argv[argc] = NULL;
    assert(argc < MAX_ARGV_ENTRIES);
    return argc;
}

bool minipal_crashdump_enable_on_crash(const char* dumpName, const char* logFilePath, int dumpType, uint32_t flags)
{
    if (s_program == NULL)
    {
        return false;
    }

    BuildCommandLine(s_argvOnCrash, dumpName, logFilePath, dumpType, flags);
    return true;
}

bool minipal_crashdump_is_enabled(void)
{
    return s_argvOnCrash[0] != NULL;
}

#ifdef CRASHDUMP_SUPPORTED

// Launches createdump and waits for it to exit.
static bool LaunchCreateDump(const char** argv, char* errorMessageBuffer, int cbErrorMessageBuffer, minipal_createdump_callback callback)
{
    assert(argv[0] != NULL);
    assert(errorMessageBuffer == NULL || cbErrorMessageBuffer > 0);

    int pipe_descs[4];
    if (pipe(pipe_descs) == -1 || pipe(pipe_descs + 2) == -1)
    {
        if (errorMessageBuffer != NULL)
        {
            snprintf(errorMessageBuffer, cbErrorMessageBuffer, "Problem launching createdump: pipe() FAILED %s (%d)\n", strerror(errno), errno);
        }
        return false;
    }

    // from parent (write) to child (read), used to signal prctl(PR_SET_PTRACER, childpid) is done
    int child_read_pipe = pipe_descs[0];
    int parent_write_pipe = pipe_descs[1];
    // from child (write) to parent (read), used to capture createdump's stderr
    int parent_read_pipe = pipe_descs[2];
    int child_write_pipe = pipe_descs[3];

    pid_t childpid = fork();
    if (childpid == -1)
    {
        if (errorMessageBuffer != NULL)
        {
            snprintf(errorMessageBuffer, cbErrorMessageBuffer, "Problem launching createdump: fork() FAILED %s (%d)\n", strerror(errno), errno);
        }
        for (int i = 0; i < 4; i++)
        {
            close(pipe_descs[i]);
        }
        return false;
    }

    if (childpid == 0)
    {
        close(parent_read_pipe);
        close(parent_write_pipe);

        // Wait for prctl(PR_SET_PTRACER, childpid) in parent
        char buffer;
        ssize_t bytesRead;
        while ((bytesRead = read(child_read_pipe, &buffer, 1)) < 0 && errno == EINTR);
        close(child_read_pipe);

        if (bytesRead != 1)
        {
            fprintf(stderr, "Problem reading from createdump child_read_pipe: %s (%d)\n", strerror(errno), errno);
            close(child_write_pipe);
            _exit(EXIT_FAILURE);
        }

        // Only dup the child's stderr if there is error buffer
        if (errorMessageBuffer != NULL)
        {
            dup2(child_write_pipe, STDERR_FILENO);
        }

        if (callback != NULL)
        {
            int argc = 0;
            while (argv[argc] != NULL)
            {
                argc++;
            }
            exit(callback(argc, argv));
        }

        execv(argv[0], (char* const*)argv);
        if (errno == ENOENT)
        {
            fprintf(stderr, "The createdump binary does not exist: %s\n", argv[0]);
        }
        else
        {
            fprintf(stderr, "Problem launching createdump (may not have execute permissions): execv(%s) FAILED %s (%d)\n", argv[0], strerror(errno), errno);
        }
        _exit(EXIT_FAILURE);
    }

    close(child_read_pipe);
    close(child_write_pipe);
#if HAVE_PRCTL_H && HAVE_PR_SET_PTRACER
    // Gives the child process permission to use /proc/<pid>/mem and ptrace. Errors are
    // ignored because some distros don't support it, but createdump works just fine there.
    (void)prctl(PR_SET_PTRACER, childpid, 0, 0, 0);
#endif

    // Signal child that prctl(PR_SET_PTRACER, childpid) is done
    ssize_t bytesWritten;
    while ((bytesWritten = write(parent_write_pipe, "S", 1)) < 0 && errno == EINTR);
    close(parent_write_pipe);

    if (bytesWritten != 1)
    {
        fprintf(stderr, "Problem writing to createdump parent_write_pipe: %s (%d)\n", strerror(errno), errno);
        close(parent_read_pipe);
        if (errorMessageBuffer != NULL)
        {
            errorMessageBuffer[0] = 0;
        }
        return false;
    }

    // Read createdump's stderr messages (if any)
    if (errorMessageBuffer != NULL)
    {
        // Keep a bounded prefix and drain the rest to EOF so createdump never writes to a closed pipe.
        int bytesRead = 0;
        char discard[256];
        while (true)
        {
            int remaining = cbErrorMessageBuffer - 1 - bytesRead;
            ssize_t count = remaining > 0
                ? read(parent_read_pipe, errorMessageBuffer + bytesRead, remaining)
                : read(parent_read_pipe, discard, sizeof(discard));
            if (count < 0 && errno == EINTR)
            {
                continue;
            }
            if (count <= 0)
            {
                break;
            }
            if (remaining > 0)
            {
                bytesRead += (int)count;
            }
        }
        errorMessageBuffer[bytesRead] = 0;
        if (bytesRead > 0)
        {
            fputs(errorMessageBuffer, stderr);
        }
    }
    close(parent_read_pipe);

    // Parent waits until the child process is done
    int wstatus = 0;
    pid_t result = waitpid(childpid, &wstatus, 0);
    if (result != childpid)
    {
        fprintf(stderr, "Problem waiting for createdump: waitpid() FAILED result %d wstatus %08x errno %s (%d)\n",
            (int)result, wstatus, strerror(errno), errno);
        return false;
    }

    return WIFEXITED(wstatus) && WEXITSTATUS(wstatus) == 0;
}

// createdump parses these with atoi/atoll, so they are formatted as signed values.
static char* FormatInt(int value)
{
    char* buffer = (char*)malloc(32);
    if (buffer != NULL && snprintf(buffer, 32, "%d", value) < 0)
    {
        free(buffer);
        buffer = NULL;
    }
    return buffer;
}

static char* FormatInt64(int64_t value)
{
    char* buffer = (char*)malloc(32);
    if (buffer != NULL && snprintf(buffer, 32, "%lld", (long long)value) < 0)
    {
        free(buffer);
        buffer = NULL;
    }
    return buffer;
}

#endif // CRASHDUMP_SUPPORTED

// Keeps a variable in the crashing frame so that it is available in the dump
#if defined(__clang__)
__attribute__((noinline, optnone))
#else
__attribute__((noinline, optimize("O0")))
#endif
static void DoNotOptimize(const void* p)
{
    (void)p;
}

void minipal_crashdump_create_if_enabled(int signal, void* siginfoPtr, void* context, void* exceptionRecord, minipal_createdump_callback callback)
{
    DoNotOptimize(&context);

#ifdef CRASHDUMP_SUPPORTED
    if (s_argvOnCrash[0] == NULL)
    {
        return;
    }

    siginfo_t* siginfo = (siginfo_t*)siginfoPtr;
    const char* argv[MAX_ARGV_ENTRIES];
    char* signalArg = NULL;
    char* crashThreadArg = NULL;
    char* signalCodeArg = NULL;
    char* signalErrnoArg = NULL;
    char* signalAddressArg = NULL;
    char* exceptionRecordArg = NULL;

    int argc = 0;
    for (; argc < MAX_ARGV_ENTRIES && s_argvOnCrash[argc] != NULL; argc++)
    {
        argv[argc] = s_argvOnCrash[argc];
    }

    if (signal != 0)
    {
        signalArg = FormatInt(signal);
        if (signalArg != NULL)
        {
            argv[argc++] = "--signal";
            argv[argc++] = signalArg;
        }

        // This function is always called on the crashing thread.
        crashThreadArg = FormatInt((int)(uint32_t)minipal_get_current_thread_id());
        if (crashThreadArg != NULL)
        {
            argv[argc++] = "--crashthread";
            argv[argc++] = crashThreadArg;
        }

        if (siginfo != NULL)
        {
            signalCodeArg = FormatInt(siginfo->si_code);
            if (signalCodeArg != NULL)
            {
                argv[argc++] = "--code";
                argv[argc++] = signalCodeArg;
            }
            signalErrnoArg = FormatInt(siginfo->si_errno);
            if (signalErrnoArg != NULL)
            {
                argv[argc++] = "--errno";
                argv[argc++] = signalErrnoArg;
            }
            signalAddressArg = FormatInt64((int64_t)(uintptr_t)siginfo->si_addr);
            if (signalAddressArg != NULL)
            {
                argv[argc++] = "--address";
                argv[argc++] = signalAddressArg;
            }
        }

        if (exceptionRecord != NULL)
        {
            exceptionRecordArg = FormatInt64((int64_t)(uintptr_t)exceptionRecord);
            if (exceptionRecordArg != NULL)
            {
                argv[argc++] = "--exception-record";
                argv[argc++] = exceptionRecordArg;
            }
        }
    }

    argv[argc] = NULL;
    assert(argc < MAX_ARGV_ENTRIES);

    LaunchCreateDump(argv, NULL, 0, callback);

    free(signalArg);
    free(crashThreadArg);
    free(signalCodeArg);
    free(signalErrnoArg);
    free(signalAddressArg);
    free(exceptionRecordArg);
#else
    (void)signal;
    (void)siginfoPtr;
    (void)exceptionRecord;
    (void)callback;
#endif // CRASHDUMP_SUPPORTED
}

bool minipal_crashdump_generate(const char* dumpName, int dumpType, uint32_t flags, char* errorMessageBuffer, int cbErrorMessageBuffer, minipal_createdump_callback callback)
{
#ifdef CRASHDUMP_SUPPORTED
    if (s_program == NULL || dumpType <= DumpTypeUnknown || dumpType > DumpTypeMax)
    {
        return false;
    }
    if (dumpName != NULL && dumpName[0] == '\0')
    {
        dumpName = NULL;
    }

    const char* argv[MAX_ARGV_ENTRIES];
    BuildCommandLine(argv, dumpName, NULL, dumpType, flags);
    return LaunchCreateDump(argv, errorMessageBuffer, cbErrorMessageBuffer, callback);
#else
    (void)dumpName;
    (void)dumpType;
    (void)flags;
    (void)errorMessageBuffer;
    (void)cbErrorMessageBuffer;
    (void)callback;
    return false;
#endif // CRASHDUMP_SUPPORTED
}
