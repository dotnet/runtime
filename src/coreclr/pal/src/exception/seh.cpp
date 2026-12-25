// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

/*++



Module Name:

    seh.cpp

Abstract:

    Implementation of exception API functions.



--*/

#include "pal/seh.hpp"
#include "pal/dbgmsg.h"
#include "pal/debug.h"
#include "pal/process.h"
#include "pal/signal.hpp"
#include "pal/context.h"

#if HAVE_MACH_EXCEPTIONS
#include "machexception.h"
#else
#include <signal.h>
#endif

#include <string.h>
#include <unistd.h>
#include <pthread.h>
#include <stdlib.h>
#include <utility>
#if !defined(TARGET_WASMARCH)
#include <dlfcn.h>
#endif

SET_DEFAULT_DEBUG_CHANNEL(EXCEPT);

/* Constant and type definitions **********************************************/

/* Bit 28 of exception codes is reserved. */
const UINT RESERVED_SEH_BIT = 0x800000;

/* Internal variables definitions **********************************************/

PHARDWARE_EXCEPTION_HANDLER g_hardwareExceptionHandler = NULL;
// Function to check if an activation can be safely injected at a specified context
PHARDWARE_EXCEPTION_SAFETY_CHECK_FUNCTION g_safeExceptionCheckFunction = NULL;

PGET_GCMARKER_EXCEPTION_CODE g_getGcMarkerExceptionCode = NULL;

// Return address of the SEHProcessException, which is used to enable walking over
// the signal handler trampoline on some Unixes where the libunwind cannot do that.
void* g_SEHProcessExceptionReturnAddress = NULL;
void* g_InvokeActivationHandlerReturnAddress = NULL;

/*++
Function:
    PAL_InitializeExceptionHandling

    See pal.h.
--*/
DWORD
PALAPI
PAL_InitializeExceptionHandling(BOOL runningInExe)
{
    static pthread_mutex_t initLock = PTHREAD_MUTEX_INITIALIZER;
    static bool initialized = false;

    pthread_mutex_lock(&initLock);

    DWORD error = ERROR_SUCCESS;
    if (!initialized)
    {
#if HAVE_MACH_EXCEPTIONS
        // The Mach exception port has to be set up before any thread enables it.
        if (!SEHInitializeMachExceptions())
        {
            error = ERROR_PALINIT_INITIALIZE_MACH_EXCEPTION;
        }
        else
#endif // HAVE_MACH_EXCEPTIONS
        if (!SEHInitializeSignals())
        {
            error = ERROR_PALINIT_SEH;
        }
        else if (!PAL_InitializeExceptionHandlingForCurrentThread())
        {
            error = ERROR_NOT_ENOUGH_MEMORY;
        }
#ifndef TARGET_WASMARCH
        else
        {
            // createdump lives next to the module that contains this code, which is
            // libcoreclr or, for single-file apps, the executable.
            Dl_info info;
            if (dladdr((void*)&PAL_InitializeExceptionHandling, &info) == 0 || info.dli_fname == nullptr ||
                !PROCAbortInitialize(info.dli_fname, runningInExe))
            {
                error = ERROR_PALINIT_PROCABORT_INITIALIZE;
            }
        }
#endif // !TARGET_WASMARCH

        initialized = (error == ERROR_SUCCESS);
    }

    pthread_mutex_unlock(&initLock);
    return error;
}

/*++
Function:
    PAL_SetHardwareExceptionHandler

    Register a hardware exception handler.

Parameters:
    handler - exception handler

Return value:
    None
--*/
VOID
PALAPI
PAL_SetHardwareExceptionHandler(
    IN PHARDWARE_EXCEPTION_HANDLER exceptionHandler,
    IN PHARDWARE_EXCEPTION_SAFETY_CHECK_FUNCTION exceptionCheckFunction)
{
    g_hardwareExceptionHandler = exceptionHandler;
    g_safeExceptionCheckFunction = exceptionCheckFunction;
}

/*++
Function:
    PAL_SetGetGcMarkerExceptionCode

    Register a function that determines if the specified IP has code that is a GC marker for GCCover.

Parameters:
    getGcMarkerExceptionCode - the function to register

Return value:
    None
--*/
VOID
PALAPI
PAL_SetGetGcMarkerExceptionCode(
    IN PGET_GCMARKER_EXCEPTION_CODE getGcMarkerExceptionCode)
{
    g_getGcMarkerExceptionCode = getGcMarkerExceptionCode;
}

/*++
Function:
    EnsureExceptionRecordsOnHeap

    Helper function to move records from stack to heap.

Parameters:
    PAL_SEHException* exception
--*/
static void EnsureExceptionRecordsOnHeap(PAL_SEHException* exception)
{
    if( !exception->RecordsOnStack ||
        exception->ExceptionPointers.ExceptionRecord == NULL )
    {
        return;
    }

    CONTEXT* contextRecord = exception->ExceptionPointers.ContextRecord;
    EXCEPTION_RECORD* exceptionRecord = exception->ExceptionPointers.ExceptionRecord;

    CONTEXT* contextRecordCopy;
    EXCEPTION_RECORD* exceptionRecordCopy;
    AllocateExceptionRecords(&exceptionRecordCopy, &contextRecordCopy);

    *exceptionRecordCopy = *exceptionRecord;
    *contextRecordCopy = *contextRecord;

    exception->ExceptionPointers.ExceptionRecord = exceptionRecordCopy;
    exception->ExceptionPointers.ContextRecord = contextRecordCopy;
    exception->RecordsOnStack = false;
}

/*++
Function:
    SEHProcessException

    Send the PAL exception to any handler registered.

Parameters:
    PAL_SEHException* exception

Return value:
    Returns TRUE if the exception happened in managed code and the execution should
    continue (with possibly modified context).
    Returns FALSE if the exception happened in managed code and it was not handled.
    In case the exception was handled by calling a catch handler, it doesn't return at all.
--*/
BOOL
SEHProcessException(PAL_SEHException* exception)
{
    g_SEHProcessExceptionReturnAddress = _ReturnAddress();

    CONTEXT* contextRecord = exception->GetContextRecord();
    EXCEPTION_RECORD* exceptionRecord = exception->GetExceptionRecord();

    if (!IsInDebugBreak(exceptionRecord->ExceptionAddress))
    {
        if (g_hardwareExceptionHandler != NULL)
        {
            _ASSERTE(g_safeExceptionCheckFunction != NULL);
            // Check if it is safe to handle the hardware exception (the exception happened in managed code
            // or in a jitter helper or it is a debugger breakpoint)
            if (g_safeExceptionCheckFunction(contextRecord, exceptionRecord))
            {
                EnsureExceptionRecordsOnHeap(exception);
                if (g_hardwareExceptionHandler(exception))
                {
                    // The exception happened in managed code and the execution should continue.
                    return TRUE;
                }

                // The exception was a single step or a breakpoint and it was not handled by the debugger.
            }
        }
    }

    // Unhandled hardware exception pointers->ExceptionRecord->ExceptionCode at pointers->ExceptionRecord->ExceptionAddress
    return FALSE;
}

#if !defined(TARGET_WASI)
// The WASI build provides equivalent stubs in arch/wasm/stubs.cpp.

// Frame pointer relative offset of a local containing a pointer to the windows style context of a location
// where a hardware exception occurred.
int g_hardware_exception_context_locvar_offset = 0;
// Frame pointer relative offset of a local containing a pointer to the windows style context of a location
// where an activation signal interrupted the thread.
int g_inject_activation_context_locvar_offset = 0;

/*++
Function:
    PAL_UnwindSignalHandlerFrame

    See pal.h.
--*/
BOOL
PALAPI
PAL_UnwindSignalHandlerFrame(CONTEXT *context)
{
    DWORD64 curPc = CONTEXTGetPC(context);

    // Check if the PC is the return address from the SEHProcessException.
    // If that's the case, extract its local variable containing a pointer to the windows style context of the hardware
    // exception and return that. This skips the hardware signal handler trampoline that the libunwind
    // cannot cross on some systems. On macOS, it skips a similar trampoline we create in HijackFaultingThread.
    if ((void*)curPc == g_SEHProcessExceptionReturnAddress)
    {
        CONTEXT* exceptionContext = *(CONTEXT**)(CONTEXTGetFP(context) + g_hardware_exception_context_locvar_offset);
        memcpy(context, exceptionContext, sizeof(CONTEXT));

        return TRUE;
    }

    // Check if the PC is the return address from the InvokeActivationHandler.
    // If that's the case, extract its local variable containing a pointer to the windows style context of the activation
    // injection location and return that. This skips the signal handler trampoline that the libunwind
    // cannot cross on some systems.
    if ((void*)curPc == g_InvokeActivationHandlerReturnAddress)
    {
        CONTEXT* activationContext = (CONTEXT*)(CONTEXTGetFP(context) + g_inject_activation_context_locvar_offset);
        memcpy(context, activationContext, sizeof(CONTEXT));

        return TRUE;
    }

    return FALSE;
}

struct ExceptionRecords
{
    CONTEXT ContextRecord;
    EXCEPTION_RECORD ExceptionRecord;
};

// Max number of fallback contexts that are used when malloc fails to allocate ExceptionRecords structure
static const int MaxFallbackContexts = sizeof(size_t) * 8;
// Array of fallback contexts
static ExceptionRecords s_fallbackContexts[MaxFallbackContexts];
// Bitmap used for allocating fallback contexts - bits set to 1 represent already allocated context.
static volatile size_t s_allocatedContextsBitmap = 0;

/*++
Function:
    AllocateExceptionRecords

    Allocate EXCEPTION_RECORD and CONTEXT structures for an exception.
Parameters:
    exceptionRecord - output pointer to the allocated exception record
    contextRecord - output pointer to the allocated context record
--*/
VOID
AllocateExceptionRecords(EXCEPTION_RECORD** exceptionRecord, CONTEXT** contextRecord)
{
    ExceptionRecords* records;
    if (posix_memalign((void**)&records, alignof(ExceptionRecords), sizeof(ExceptionRecords)) != 0)
    {
        size_t bitmap;
        size_t newBitmap;
        int index;

        do
        {
            bitmap = s_allocatedContextsBitmap;
            index = __builtin_ffsl(~bitmap) - 1;
            if (index < 0)
            {
                PROCAbort();
            }

            newBitmap = bitmap | ((size_t)1 << index);
        }
        while (__sync_val_compare_and_swap(&s_allocatedContextsBitmap, bitmap, newBitmap) != bitmap);

        records = &s_fallbackContexts[index];
    }

    *contextRecord = &records->ContextRecord;
    *exceptionRecord = &records->ExceptionRecord;
}

/*++
Function:
    PAL_FreeExceptionRecords

    Free EXCEPTION_RECORD and CONTEXT structures of an exception that were allocated by the
    AllocateExceptionRecords.
Parameters:
    exceptionRecord - exception record
    contextRecord - context record
--*/
VOID
PALAPI
PAL_FreeExceptionRecords(IN EXCEPTION_RECORD *exceptionRecord, IN CONTEXT *contextRecord) noexcept
{
    // Both records are allocated at once and the allocated memory starts at the contextRecord
    ExceptionRecords* records = (ExceptionRecords*)contextRecord;
    if ((records >= &s_fallbackContexts[0]) && (records < &s_fallbackContexts[MaxFallbackContexts]))
    {
        int index = records - &s_fallbackContexts[0];
        __sync_fetch_and_and(&s_allocatedContextsBitmap, ~((size_t)1 << index));
    }
    else
    {
        free(contextRecord);
    }
}

/*++
Function:
    RtlpRaiseException

Parameters:
    ExceptionRecord - the Windows exception record to throw
--*/
PAL_NORETURN
__attribute__((noinline))
__attribute__((NOOPT_ATTRIBUTE))
static void
RtlpRaiseException(EXCEPTION_RECORD *ExceptionRecord, CONTEXT *ContextRecord)
{
    throw PAL_SEHException(ExceptionRecord, ContextRecord);
}

/*++
Function:
  RaiseException

See MSDN doc.
--*/
// no PAL_NORETURN, as callers must assume this can return for continuable exceptions.
__attribute__((noinline))
VOID
PALAPI
RaiseException(IN DWORD dwExceptionCode,
               IN DWORD dwExceptionFlags,
               IN DWORD nNumberOfArguments,
               IN CONST ULONG_PTR *lpArguments)
{
    // PERF_ENTRY_ONLY is used here because RaiseException may or may not
    // return. We can not get latency data without PERF_EXIT. For this reason,
    // PERF_ENTRY_ONLY is used to profile frequency only.
    PERF_ENTRY_ONLY(RaiseException);
    ENTRY("RaiseException(dwCode=%#x, dwFlags=%#x, nArgs=%u, lpArguments=%p)\n",
          dwExceptionCode, dwExceptionFlags, nNumberOfArguments, lpArguments);

    /* Validate parameters */
    if (dwExceptionCode & RESERVED_SEH_BIT)
    {
        WARN("Exception code %08x has bit 28 set; clearing it.\n", dwExceptionCode);
        dwExceptionCode ^= RESERVED_SEH_BIT;
    }

    if (nNumberOfArguments > EXCEPTION_MAXIMUM_PARAMETERS)
    {
        WARN("Number of arguments (%d) exceeds the limit "
            "EXCEPTION_MAXIMUM_PARAMETERS (%d); ignoring extra parameters.\n",
            nNumberOfArguments, EXCEPTION_MAXIMUM_PARAMETERS);
        nNumberOfArguments = EXCEPTION_MAXIMUM_PARAMETERS;
    }

    CONTEXT *contextRecord;
    EXCEPTION_RECORD *exceptionRecord;
    AllocateExceptionRecords(&exceptionRecord, &contextRecord);

    ZeroMemory(exceptionRecord, sizeof(EXCEPTION_RECORD));

    exceptionRecord->ExceptionCode = dwExceptionCode;
    exceptionRecord->ExceptionFlags = dwExceptionFlags;
    exceptionRecord->ExceptionRecord = NULL;
    exceptionRecord->ExceptionAddress = NULL;
    exceptionRecord->NumberParameters = nNumberOfArguments;
    if (nNumberOfArguments)
    {
        CopyMemory(exceptionRecord->ExceptionInformation, lpArguments,
                   nNumberOfArguments * sizeof(ULONG_PTR));
    }

    ZeroMemory(contextRecord, sizeof(CONTEXT));

    RtlpRaiseException(exceptionRecord, contextRecord);

    LOGEXIT("RaiseException returns\n");
}

#endif // !TARGET_WASI
