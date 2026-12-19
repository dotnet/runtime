// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#ifndef HAVE_MINIPAL_DEBUGGER_H
#define HAVE_MINIPAL_DEBUGGER_H

#include <stdbool.h>
#include <minipal/utils.h>

#ifdef _MSC_VER
#include <intrin.h>
#endif

#ifdef __cplusplus
extern "C" {
#endif

/**
 * Check if the minipal can check for a native debugger.
 *
 * @return true if the minipal can check if a native debugger is attached, false otherwise.
 */
bool minipal_can_check_for_native_debugger(void);

/**
 * Check if a native debugger is attached to the current process.
 *
 * @return true if a debugger is attached, false otherwise.
 */
bool minipal_is_native_debugger_present(void);

#ifdef __cplusplus
}
#endif

/**
 * Stop in the attached native debugger, or terminate the process if there is none.
 * This is a macro so that the debugger stops on the caller's line.
 */
#if defined(_MSC_VER)
#define minipal_debugbreak() __debugbreak()
#elif __has_builtin(__builtin_debugtrap)
#define minipal_debugbreak() __builtin_debugtrap()
#else
#ifdef __cplusplus
extern "C"
#endif
void minipal_raise_sigtrap(void);
#define minipal_debugbreak() minipal_raise_sigtrap()
#endif

#endif // HAVE_MINIPAL_DEBUGGER_H
