// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Only in the shared library: the static JIT gets these from the VM.

#include "jitpch.h"
#ifdef _MSC_VER
#pragma hdrstop
#endif

#if defined(HOST_ARM64) && defined(HOST_UNIX)
// Read by the Interlocked* functions in pal.h. The JIT doesn't use LSE atomics.
bool g_arm64_atomics_present = false;
#endif
