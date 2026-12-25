// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

/*++
Module Name:
    include/pal/dbgmsg.h

Abstract:
    Assertion macros for the PAL implementation. The trace macros are left over from the
    PAL's removed tracing and compile to nothing.
--*/

#ifndef _PAL_DBGMSG_H_
#define _PAL_DBGMSG_H_

#include "pal/palinternal.h"
#include "config.h"
#include "pal/perftrace.h"
#include "pal/debug.h"
#include <minipal/debugger.h>

#define NOTRACE(...)

#define TRACE     NOTRACE
#define TRACE_(x) NOTRACE
#define WARN      NOTRACE
#define ENTRY_EXTERNAL NOTRACE
#define ENTRY     NOTRACE
#define LOGEXIT   NOTRACE
#define DBGOUT    NOTRACE
#define ERROR     NOTRACE
#define ERROR_(x) NOTRACE

#define SET_DEFAULT_DEBUG_CHANNEL(x)
#define CHECK_STACK_ALIGN

#if !defined(_DEBUG)

#define ASSERT(...)
#define _ASSERT(expr)
#define _ASSERTE(expr)
#define _ASSERT_MSG(...)

#else // defined(_DEBUG)

#define ASSERT(...)                                                                             \
    do                                                                                          \
    {                                                                                           \
        fprintf(stderr, "PAL ASSERT FAILED in %s (%s:%d): ", __FUNCTION__, __FILE__, __LINE__); \
        fprintf(stderr, __VA_ARGS__);                                                           \
        fflush(stderr);                                                                         \
        minipal_debugbreak();                                                                   \
    } while (0)

#define _ASSERT(expr) do { if (!(expr)) { ASSERT("%s\n", #expr); } } while (0)
#define _ASSERTE(expr) do { if (!(expr)) { ASSERT("Expression: %s\n", #expr); } } while (0)
#define _ASSERT_MSG(expr, ...) \
    do { \
        if (!(expr)) \
        { \
            ASSERT("Expression: " #expr ", Description: " __VA_ARGS__); \
        } \
    } while (0)

#endif // !_DEBUG

#endif // _PAL_DBGMSG_H_
