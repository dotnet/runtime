// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

/*++
Module Name:
    process.cpp

Abstract:
    Implementation of process object and functions related to processes.
--*/

#include "pal/dbgmsg.h"
SET_DEFAULT_DEBUG_CHANNEL(PROCESS); // some headers have code with asserts, so do this first

#include "pal/palinternal.h"
#include "pal/process.h"
#include "pal/debug.h"
#include "pal/utils.h"
#include "pal/stackstring.hpp"
#include "pal/signal.hpp"


#include <generatedumpflags.h>
#include <clrconfignocache.h>
#include <unix/CreateDumpLauncher.h>
#include <minipal/time.h>
#include <minipal/thread.h>

#include <errno.h>
#if HAVE_POLL
#include <poll.h>
#else
#include "pal/fakepoll.h"
#endif  // HAVE_POLL

#include <unistd.h>
#include <fcntl.h>
#include <sys/mman.h>
#include <sys/types.h>
#include <sys/stat.h>
#include <signal.h>
#include <sys/time.h>
#include <sys/resource.h>
#include <debugmacrosext.h>
#include <semaphore.h>
#include <stdint.h>
#include <dlfcn.h>
#include <limits.h>

#ifdef __linux__
#include <linux/membarrier.h>
#include <sys/syscall.h>
#define membarrier(...) syscall(__NR_membarrier, __VA_ARGS__)
#elif HAVE_SYS_MEMBARRIER_H
#include <sys/membarrier.h>
#ifdef TARGET_BROWSER
#define membarrier(cmd, flags, cpu_id) 0 // browser/wasm is currently single threaded
#endif
#endif

#ifdef __APPLE__
#include <pwd.h>
#include <sys/sysctl.h>
#include <mach/task.h>
#include <mach/vm_map.h>
extern "C"
{
#  include <mach/thread_state.h>
}

#define CHECK_MACH(_msg, machret) do {                                      \
        if (machret != KERN_SUCCESS)                                        \
        {                                                                   \
            char _szError[1024];                                            \
            snprintf(_szError, ARRAY_SIZE(_szError), "%s: %u: %s", __FUNCTION__, __LINE__, _msg);  \
            mach_error(_szError, machret);                                  \
            abort();                                                        \
        }                                                                   \
    } while (false)
#endif // __APPLE__

#ifdef __NetBSD__
#include <sys/cdefs.h>
#include <sys/param.h>
#include <sys/sysctl.h>
#include <kvm.h>
#endif

#ifdef __FreeBSD__
#include <sys/sysctl.h>
#include <sys/user.h>
#endif

#ifdef __HAIKU__
#include <image.h>
#include <OS.h>
#endif

// Thread ID of the thread that started terminating the process
static Volatile<LONG> terminator = 0;

static SIZE_T InterlockedCompareExchangeSizeT(SIZE_T volatile* destination, SIZE_T exchange, SIZE_T comparand)
{
#ifdef HOST_64BIT
    LONGLONG result = InterlockedCompareExchange64(
        reinterpret_cast<LONGLONG volatile*>(destination),
        *reinterpret_cast<LONGLONG*>(&exchange),
        *reinterpret_cast<LONGLONG*>(&comparand));
    return *reinterpret_cast<SIZE_T*>(&result);
#else
    LONG result = InterlockedCompareExchange(
        reinterpret_cast<LONG volatile*>(destination),
        *reinterpret_cast<LONG*>(&exchange),
        *reinterpret_cast<LONG*>(&comparand));
    return *reinterpret_cast<SIZE_T*>(&result);
#endif
}

// Id of thread generating a core dump
SIZE_T g_crashingThreadId = 0;

// Function to call during PAL/process shutdown/abort
Volatile<PSHUTDOWN_CALLBACK> g_shutdownCallback = nullptr;

// Function to call instead of exec'ing the createdump binary.  Used by single-file and native AOT hosts.
Volatile<PCREATEDUMP_CALLBACK> g_createdumpCallback = nullptr;
// Function to call to log the managed callstack for a signal. Used by Android since CoreCLR doesn't support CreateDump on Android.
Volatile<PLOGMANAGEDCALLSTACKFORSIGNAL_CALLBACK> g_logManagedCallstackForSignalCallback = nullptr;

// Read from the fatal-signal path (PROCCreateCrashDumpIfEnabled) and written
// once during startup via PAL_SetInProcCrashReportCallback; use Volatile<>
// to match the publication ordering of g_logManagedCallstackForSignalCallback.
// PAL has no direct dependency on the in-proc crash reporter library; the
// reporter registers itself by installing this signal-safe callback. When
// no callback is registered, the fatal-signal path falls back to the
// out-of-proc createdump utility, whose command line PROCAbortInitialize
// builds.
static Volatile<PINPROCCRASHREPORT_CALLBACK> g_inProcCrashReportCallback = nullptr;

static bool TryEnterCrashDumpGate(CrashDumpSerializeMode serializeMode);

static void ExitCrashDumpGate(CrashDumpSerializeMode serializeMode);

/*++
Function:
  PROCEnterTermination

  Makes the calling thread the one that terminates the process. If another
  thread is already terminating the process, blocks forever.
--*/
static void PROCEnterTermination()
{
    LONG currentThreadId = (LONG)minipal_get_current_thread_id();
    LONG oldTerminator = InterlockedCompareExchange(&terminator, currentThreadId, 0);
    if (oldTerminator != 0 && oldTerminator != currentThreadId)
    {
        // Another thread is terminating the process; wait for it.
        while (true)
        {
            poll(NULL, 0, INFTIM);
        }
    }
}

/*++
Function:
  GetCurrentProcess

See MSDN doc.
--*/
HANDLE
PALAPI
GetCurrentProcess(
          VOID)
{
    // Return a pseudo handle
    return (HANDLE)(INT_PTR)-1;
}

/*++
Function:
  ExitProcess

See MSDN doc.
--*/
PAL_NORETURN
VOID
PALAPI
ExitProcess(
    IN UINT uExitCode)
{
    PROCEnterTermination();
    PROCNotifyProcessShutdown();
    exit(uExitCode);
}

/*++
Function:
  TerminateProcess

Note:
  hProcess must be the current process pseudo-handle.

See MSDN doc.
--*/
BOOL
PALAPI
TerminateProcess(
    IN HANDLE hProcess,
    IN UINT uExitCode)
{
    _ASSERTE(hProcess == GetCurrentProcess());

    PROCEnterTermination();

    // abort() doesn't run atexit handlers and can produce a core dump, which is appropriate
    // here. The exit code 128 + SIGTERM means that the process was terminated by SIGTERM.
    PROCAbort(uExitCode == (128 + SIGTERM) ? SIGTERM : SIGABRT);
    return FALSE;
}

/*++
Function:
  RaiseFailFastException

See MSDN doc.
--*/
VOID
PALAPI
DECLSPEC_NORETURN
RaiseFailFastException(
    IN PEXCEPTION_RECORD pExceptionRecord,
    IN PCONTEXT pContextRecord,
    IN DWORD dwFlags)
{
    PROCEnterTermination();
    for (;;) PROCAbort();
}

/*++
Function:
  PAL_Shutdown

Abstract:
  Runs the shutdown callback without exiting the current process.
--*/
void
PALAPI
PAL_Shutdown(
    void)
{
    PROCEnterTermination();
    PROCNotifyProcessShutdown();
}

/*++
Function:
  PAL_SetShutdownCallback

Abstract:
  Sets a callback that is executed when the PAL is shut down because of
  ExitProcess, TerminateProcess or PAL_Shutdown.

  NOTE: Currently only one callback can be set at a time.
--*/
PALIMPORT
VOID
PALAPI
PAL_SetShutdownCallback(
    IN PSHUTDOWN_CALLBACK callback)
{
    _ASSERTE(g_shutdownCallback == nullptr);
    g_shutdownCallback = callback;
}

/*++
Function:
  PAL_SetCreateDumpCallback

Abstract:
  Sets a callback that is executed when create dump is launched to create a crash dump.

  NOTE: Currently only one callback can be set at a time.
--*/
PALIMPORT
VOID
PALAPI
PAL_SetCreateDumpCallback(
    IN PCREATEDUMP_CALLBACK callback)
{
    _ASSERTE(g_createdumpCallback == nullptr);
    g_createdumpCallback = callback;
}
/*++
Function:
  PAL_SetLogManagedCallstackForSignalCallback

Abstract:
  Sets a callback that is executed when a signal is received to log the managed callstack.
  Used by Android CoreCLR since CreateDump is not supported on Android.

  NOTE: Currently only one callback can be set at a time.
--*/
PALIMPORT
VOID
PALAPI
PAL_SetLogManagedCallstackForSignalCallback(
    IN PLOGMANAGEDCALLSTACKFORSIGNAL_CALLBACK callback)
{
    _ASSERTE(g_logManagedCallstackForSignalCallback == nullptr);
    g_logManagedCallstackForSignalCallback = callback;
}

/*++
Function:
  PAL_SetInProcCrashReportCallback

Abstract:
  Sets a callback that is invoked from the fatal-signal path to let the host
  emit an in-proc crash report (used by Android CoreCLR in place of
  out-of-proc createdump).

  NOTE: Currently only one callback can be set at a time.
--*/
VOID
PALAPI
PAL_SetInProcCrashReportCallback(
    IN PINPROCCRASHREPORT_CALLBACK callback)
{
    _ASSERTE(g_inProcCrashReportCallback == nullptr);
    g_inProcCrashReportCallback = callback;
}

/*++
Function
  PROCNotifyProcessShutdown

  Calls the abort handler to do any shutdown cleanup. Call be called
  from the unhandled native exception handler.

(no return value)
--*/
VOID
PROCNotifyProcessShutdown(bool isExecutingOnAltStack)
{
    // Call back into the coreclr to clean up the debugger transport pipes
    PSHUTDOWN_CALLBACK callback = InterlockedExchangePointer(&g_shutdownCallback, NULL);
    if (callback != NULL)
    {
        callback(isExecutingOnAltStack);
    }
}

/*++
Function
  PROCNotifyProcessShutdownDestructor

  Called at process exit, invokes process shutdown notification

(no return value)
--*/
__attribute__((destructor))
VOID
PROCNotifyProcessShutdownDestructor()
{
    PROCNotifyProcessShutdown(/* isExecutingOnAltStack */ false);
}

// Runs in the forked createdump child when a host registered a createdump callback.
static int PROCRunCreateDumpCallback(int argc, const char** argv)
{
    // Remove the signal handlers inherited from the runtime process
    SEHCleanupSignals(true /* isChildProcess */);

    int result = g_createdumpCallback(argc, argv);

    // Clear the shutdown callback; otherwise the child's exit would run the
    // diagnostic server shutdown, which causes all sorts of problems.
    g_shutdownCallback = nullptr;
    return result;
}

static CreateDumpCallback PROCGetCreateDumpCallback()
{
    return g_createdumpCallback != nullptr ? PROCRunCreateDumpCallback : nullptr;
}

/*++
Function
  PROCAbortInitialize()

Abstract
  Initialize the createdump launcher for the module at modulePath and, if
  enabled, the command line used when the process crashes. Doing all of this ahead of time so nothing is
  allocated or copied in PROCAbort/signal handler.

Return
  TRUE - succeeds, FALSE - fails

--*/
BOOL
PROCAbortInitialize(const char* modulePath, BOOL runningInExe)
{
    // createdump lives next to modulePath.
    const char* last = strrchr(modulePath, '/');
    size_t directoryLength = last != nullptr ? (size_t)(last - modulePath + 1) : 0;
    if (!CreateDumpInitialize(modulePath, directoryLength, runningInExe ? "--singlefile" : nullptr))
    {
        return FALSE;
    }

    CLRConfigNoCache enabledCfg = CLRConfigNoCache::Get("DbgEnableMiniDump", /*noprefix*/ false, &getenv);

    DWORD enabled = 0;
    if (enabledCfg.IsSet() && enabledCfg.TryAsInteger(10, enabled) && enabled)
    {
        CLRConfigNoCache dmpNameCfg = CLRConfigNoCache::Get("DbgMiniDumpName", /*noprefix*/ false, &getenv);
        const char* dumpName = dmpNameCfg.IsSet() ? dmpNameCfg.AsString() : nullptr;

        CLRConfigNoCache dmpLogToFileCfg = CLRConfigNoCache::Get("CreateDumpLogToFile", /*noprefix*/ false, &getenv);
        const char* logFilePath = dmpLogToFileCfg.IsSet() ? dmpLogToFileCfg.AsString() : nullptr;

        CLRConfigNoCache dmpTypeCfg = CLRConfigNoCache::Get("DbgMiniDumpType", /*noprefix*/ false, &getenv);
        DWORD dumpType = DumpTypeUnknown;
        if (dmpTypeCfg.IsSet())
        {
            (void)dmpTypeCfg.TryAsInteger(10, dumpType);
            if (dumpType <= DumpTypeUnknown || dumpType > DumpTypeMax)
            {
                dumpType = DumpTypeUnknown;
            }
        }

        ULONG32 flags = GenerateDumpFlagsNone;
        CLRConfigNoCache createDumpDiag = CLRConfigNoCache::Get("CreateDumpDiagnostics", /*noprefix*/ false, &getenv);
        DWORD val = 0;
        if (createDumpDiag.IsSet() && createDumpDiag.TryAsInteger(10, val) && val == 1)
        {
            flags |= GenerateDumpFlagsLoggingEnabled;
        }
        CLRConfigNoCache createDumpVerboseDiag = CLRConfigNoCache::Get("CreateDumpVerboseDiagnostics", /*noprefix*/ false, &getenv);
        val = 0;
        if (createDumpVerboseDiag.IsSet() && createDumpVerboseDiag.TryAsInteger(10, val) && val == 1)
        {
            flags |= GenerateDumpFlagsVerboseLoggingEnabled;
        }
        CLRConfigNoCache enabledReportCfg = CLRConfigNoCache::Get("EnableCrashReport", /*noprefix*/ false, &getenv);
        val = 0;
        if (enabledReportCfg.IsSet() && enabledReportCfg.TryAsInteger(10, val) && val == 1)
        {
            flags |= GenerateDumpFlagsCrashReportEnabled;
        }
        CLRConfigNoCache enabledReportOnlyCfg = CLRConfigNoCache::Get("EnableCrashReportOnly", /*noprefix*/ false, &getenv);
        val = 0;
        if (enabledReportOnlyCfg.IsSet() && enabledReportOnlyCfg.TryAsInteger(10, val) && val == 1)
        {
            flags |= GenerateDumpFlagsCrashReportOnlyEnabled;
        }

        if (!CreateDumpEnableOnCrash(dumpName, logFilePath, dumpType, flags))
        {
            return FALSE;
        }
    }
    return TRUE;
}

/*++
Function:
  PAL_GenerateCoreDump

Abstract:
  Public entry point to create a crash dump of the process.

Parameters:
    dumpName
    dumpType:
        Normal = 1,
        WithHeap = 2,
        Triage = 3,
        Full = 4
    flags
        See enum

Return:
    TRUE success
    FALSE failed
--*/
BOOL
PALAPI
PAL_GenerateCoreDump(
    LPCSTR dumpName,
    INT dumpType,
    ULONG32 flags,
    LPSTR errorMessageBuffer,
    INT cbErrorMessageBuffer)
{
    return CreateDumpGenerate(dumpName, dumpType, flags, errorMessageBuffer, cbErrorMessageBuffer, PROCGetCreateDumpCallback());
}

static LPCWSTR GetSignalName(int signal)
{
    switch (signal)
    {
        case SIGSEGV: return W("SIGSEGV");
        case SIGBUS:  return W("SIGBUS");
        case SIGFPE:  return W("SIGFPE");
        case SIGILL:  return W("SIGILL");
        case SIGABRT: return W("SIGABRT");
        case SIGTRAP: return W("SIGTRAP");
        case SIGTERM: return W("SIGTERM");
        default:      return W("Unknown signal");
    }
}

/*++
Function:
  PROCLogManagedCallstackForSignal

  Invokes the registered callback to log the managed callstack for a signal.
  Used by Android since CreateDump is not supported there.

Parameters:
  signal - POSIX signal number

(no return value)
--*/
VOID
PROCLogManagedCallstackForSignal(int signal)
{
    if (g_logManagedCallstackForSignalCallback != nullptr)
    {
        LPCWSTR signalName = GetSignalName(signal);
        g_logManagedCallstackForSignalCallback(signalName);
    }
}

/*++
Function:
  TryEnterCrashDumpGate

  Serializes so that one thread generates a crash dump or in-proc crash report at a time.
  The first thread to arrive wins the gate; concurrent threads wait (or not) depending on the
  mode. See CrashDumpSerializeMode.

Return:
  TRUE  - the calling thread owns the gate.
  FALSE - the calling thread does not own the gate. Returned for
          CrashDumpSerialize_NoWait and for a reentrant call by the owning
          thread; a losing non-owner CrashDumpSerialize_WaitInfinite thread
          blocks indefinitely instead and never returns.
--*/
static bool
TryEnterCrashDumpGate(CrashDumpSerializeMode serializeMode)
{
    if (serializeMode == CrashDumpSerialize_None)
    {
        // No serialization requested.
        return true;
    }

    SIZE_T currentThreadId = (SIZE_T)minipal_get_current_thread_id();
    SIZE_T previousThreadId = InterlockedCompareExchangeSizeT(&g_crashingThreadId, currentThreadId, 0);
    if (previousThreadId == 0)
    {
        // Won the gate.
        return true;
    }

    // Lost the gate, or this is a reentrant call on the owning thread. A
    // WaitInfinite contender (other than the owner) waits indefinitely; the owner
    // and CrashDumpSerialize_NoWait fall through and return immediately.
    if (previousThreadId != currentThreadId && serializeMode == CrashDumpSerialize_WaitInfinite)
    {
        // The winner generates diagnostics and should terminate the process.
        // Wait here until that happens.
        while (true)
        {
#if HAVE_POLL
            poll(NULL, 0, INFTIM);
#else
            pause();
#endif
        }
    }

    return false;
}

/*++
Function:
  ExitCrashDumpGate

  Releases the gate acquired by TryEnterCrashDumpGate. Only the owning thread
  releases the gate; a call from any other thread is a no-op.
--*/
static void
ExitCrashDumpGate(CrashDumpSerializeMode serializeMode)
{
    // CrashDumpSerialize_None never acquired the gate, and
    // CrashDumpSerialize_WaitInfinite intentionally leaves it held.
    if (serializeMode == CrashDumpSerialize_None || serializeMode == CrashDumpSerialize_WaitInfinite)
    {
        return;
    }

    // Re-arm the gate so a later crash can generate diagnostics again, but only
    // if this thread still owns it.
    SIZE_T currentThreadId = (SIZE_T)minipal_get_current_thread_id();
    InterlockedCompareExchangeSizeT(&g_crashingThreadId, 0, currentThreadId);
}

/*++
Function:
  PROCCreateInProcCrashReport

  Invokes the host-registered in-proc crash report callback, serializing
  concurrent crash diagnostics per serializeMode through the shared gate.
  Can be called from the unhandled native exception handler.

Parameters:
  signal - POSIX signal number
  siginfo - POSIX signal info or nullptr
  context - signal context or nullptr
  serializeMode - how to serialize concurrent crash diagnostics

(no return value)
--*/
static VOID
PROCCreateInProcCrashReport(int signal, siginfo_t* siginfo, void* context, CrashDumpSerializeMode serializeMode)
{
    if (!TryEnterCrashDumpGate(serializeMode))
    {
        return;
    }

    // The host emits its report from this signal frame.
    PINPROCCRASHREPORT_CALLBACK callback = g_inProcCrashReportCallback;
    if (callback != nullptr)
    {
        callback(signal, siginfo, context);
    }

    ExitCrashDumpGate(serializeMode);
}

/*++
Function:
  PROCCreateCrashDumpIfEnabled

  Creates crash dump of the process (if enabled). Can be
  called from the unhandled native exception handler.

Parameters:
  signal - POSIX signal number
  siginfo - POSIX signal info or nullptr
  context - signal context or nullptr
  serializeMode - how to serialize concurrent crash diagnostics

(no return value)
--*/
VOID
PROCCreateCrashDumpIfEnabled(int signal, siginfo_t* siginfo, void* context, CrashDumpSerializeMode serializeMode)
{
    // If a host registered an in-proc crash report callback, it owns crash
    // reporting for this process: the host emits its report from this signal
    // frame and createdump is not launched.
    if (g_inProcCrashReportCallback != nullptr)
    {
        // The in-proc crash reporter runs only on terminal crash paths. Non-terminal
        // paths that may continue execution after signal handling (e.g. SIGTERM, which
        // uses CrashDumpSerialize_None) are skipped, because the reporter does not
        // support recurrent invocations.
        if (serializeMode != CrashDumpSerialize_None)
        {
            PROCCreateInProcCrashReport(signal, siginfo, context, serializeMode);
        }
        return;
    }

    // Otherwise fall back to launching the out-of-proc createdump utility
    // and wait until it completes.
    if (CreateDumpIsEnabled() && TryEnterCrashDumpGate(serializeMode))
    {
        CreateDumpIfEnabled(signal, siginfo, context, nullptr, PROCGetCreateDumpCallback());
        ExitCrashDumpGate(serializeMode);
    }
}

/*++
Function:
  PROCAbort()

  Aborts the process after calling the shutdown cleanup handler. This function
  should be called instead of calling abort() directly.

Parameters:
  signal - POSIX signal number
  context - signal context or nullptr

  Does not return
--*/
#if !defined(HOST_ARM)
PAL_NORETURN
#endif
VOID
PROCAbort(int signal, siginfo_t* siginfo, void* context)
{
    // Do any shutdown cleanup before aborting or creating a core dump
    PROCNotifyProcessShutdown();

    PROCCreateCrashDumpIfEnabled(signal, siginfo, context, CrashDumpSerialize_WaitInfinite);

    // Restore the signals that abort() relies on to end the process. See SEHCleanupSignals.
    SEHCleanupSignals(false /* isChildProcess */);

    // Abort the process after waiting for the core dump to complete
    abort();
}
