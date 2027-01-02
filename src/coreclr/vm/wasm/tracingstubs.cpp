// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "common.h"

#if defined(TARGET_BROWSER) && !defined(FEATURE_PERFTRACING)

// The Browser Production prelink shares the JavaScript function table with Development.
extern "C" const char* SystemJS_GetMethodName(void*)
{
    return nullptr;
}

#endif // TARGET_BROWSER && !FEATURE_PERFTRACING
