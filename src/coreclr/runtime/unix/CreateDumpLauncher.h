// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#ifndef CREATEDUMPLAUNCHER_H
#define CREATEDUMPLAUNCHER_H

#include <stddef.h>
#include <stdint.h>

// Runs in the forked child instead of exec'ing createdump (single-file and other hosts
// that link createdump statically). Its return value is the child's exit code.
typedef int (*CreateDumpCallback)(int argc, const char** argv);

/**
 * Sets up the createdump launcher. Call once at startup, before any other function here.
 *
 * @param directory Directory that holds the createdump binary; it does not need a trailing '/'.
 * @param directoryLength Number of characters of directory to use.
 * @param hostArgument Extra createdump argument identifying the host (for example "--nativeaot"), or NULL.
 * @return true on success, false if out of memory.
 */
bool CreateDumpInitialize(const char* directory, size_t directoryLength, const char* hostArgument);

/**
 * Enables launching createdump when the process crashes. Does all the allocation
 * up front so that nothing is allocated in the crash path.
 *
 * @param dumpName Dump file name template, or NULL.
 * @param logFilePath createdump log file, or NULL.
 * @param dumpType One of the DumpType values in generatedumpflags.h.
 * @param flags GenerateDumpFlags values.
 * @return true on success.
 */
bool CreateDumpEnableOnCrash(const char* dumpName, const char* logFilePath, int dumpType, uint32_t flags);

/**
 * @return true if CreateDumpEnableOnCrash succeeded.
 */
bool CreateDumpIsEnabled(void);

/**
 * Launches createdump for a crash of the current thread, if enabled, and waits for it.
 * Can be called from a signal handler.
 *
 * @param signal POSIX signal number, or 0 to omit the signal details.
 * @param siginfo Signal info (siginfo_t*), or NULL.
 * @param context Signal context, or NULL. Kept alive so that it is visible in the dump.
 * @param exceptionRecord Address of the exception record, or NULL.
 * @param callback Child callback, or NULL to exec createdump.
 */
void CreateDumpIfEnabled(int signal, void* siginfo, void* context, void* exceptionRecord, CreateDumpCallback callback);

/**
 * Launches createdump to write a dump of the process and waits for it.
 *
 * @param dumpName Dump file name template, or NULL or empty for the default.
 * @param dumpType One of the DumpType values in generatedumpflags.h.
 * @param flags GenerateDumpFlags values.
 * @param errorMessageBuffer Receives createdump's stderr, or NULL.
 * @param cbErrorMessageBuffer Size of errorMessageBuffer.
 * @param callback Child callback, or NULL to exec createdump.
 * @return true if createdump succeeded.
 */
bool CreateDumpGenerate(const char* dumpName, int dumpType, uint32_t flags, char* errorMessageBuffer, int cbErrorMessageBuffer, CreateDumpCallback callback);

#endif // CREATEDUMPLAUNCHER_H
