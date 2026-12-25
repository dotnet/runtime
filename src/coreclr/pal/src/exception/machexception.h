// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

/*++
Module Name:
    machexception.h

Abstract:
    Private mach exception handling utilities for SEH
--*/

#ifndef _MACHEXCEPTION_H_
#define _MACHEXCEPTION_H_

#include <mach/mach.h>
#include <mach/mach_error.h>
#include <mach/thread_status.h>

#ifdef __cplusplus
extern "C"
{
#endif // __cplusplus

// List of exception types we will be watching for
// NOTE: if you change any of these, you need to adapt CThreadMachExceptionHandlers::s_nPortsMax below
#define PAL_EXC_ILLEGAL_MASK   (EXC_MASK_BAD_INSTRUCTION | EXC_MASK_EMULATION)
#define PAL_EXC_DEBUGGING_MASK (EXC_MASK_BREAKPOINT | EXC_MASK_SOFTWARE)
#define PAL_EXC_MANAGED_MASK   (EXC_MASK_BAD_ACCESS | EXC_MASK_ARITHMETIC)
#define PAL_EXC_ALL_MASK       (PAL_EXC_ILLEGAL_MASK | PAL_EXC_DEBUGGING_MASK | PAL_EXC_MANAGED_MASK)

// Process and thread initialization/cleanup/context routines
BOOL SEHInitializeMachExceptions();
PAL_NORETURN void MachSetThreadContext(CONTEXT *lpContext);

#ifdef __cplusplus
}

// Hooks the Mach exception ports of the current thread, once. The previous ports are restored
// when the thread exits.
BOOL SEHEnableMachExceptionsOnCurrentThread();

// Structure used to return data about a single handler to a caller.
struct MachExceptionHandler
{
    exception_mask_t m_mask;
    exception_handler_t m_handler;
    exception_behavior_t m_behavior;
    thread_state_flavor_t m_flavor;
};

// Class abstracting previously registered Mach exception handlers for a thread.
struct CThreadMachExceptionHandlers
{
public:
    // Maximum number of exception ports we hook.  Must be the count
    // of all bits set in the exception masks defined above.
    static const int s_nPortsMax = 6;

    // Saved exception ports, exactly as returned by
    // thread_swap_exception_ports.
    mach_msg_type_number_t m_nPorts;
    exception_mask_t m_masks[s_nPortsMax];
    exception_handler_t m_handlers[s_nPortsMax];
    exception_behavior_t m_behaviors[s_nPortsMax];
    thread_state_flavor_t m_flavors[s_nPortsMax];

    CThreadMachExceptionHandlers() :
        m_nPorts(-1)
    {
    }

    // Get handler details for a given type of exception. If successful the structure pointed at by
    // pHandler is filled in and true is returned. Otherwise false is returned.
    bool GetHandler(exception_type_t eException, MachExceptionHandler *pHandler);

private:
    // Look for a handler for the given exception within the given handler node. Return its index if
    // successful or -1 otherwise.
    int GetIndexOfHandler(exception_mask_t bmExceptionMask);
};
#endif // __cplusplus

#endif /* _MACHEXCEPTION_H_ */
