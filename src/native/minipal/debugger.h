// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#ifndef HAVE_MINIPAL_DEBUGGER_H
#define HAVE_MINIPAL_DEBUGGER_H

#include <stdbool.h>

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

/**
 * Stop in the attached native debugger, or terminate the process if there is none.
 */
void minipal_debugbreak(void);

#ifdef __cplusplus
}
#endif

#endif // HAVE_MINIPAL_DEBUGGER_H
