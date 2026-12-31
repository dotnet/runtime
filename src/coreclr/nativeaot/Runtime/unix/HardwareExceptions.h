// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#ifndef __HARDWARE_EXCEPTIONS_H__
#define __HARDWARE_EXCEPTIONS_H__

// Initialize hardware exception handling
bool InitializeHardwareExceptionHandling();

int32_t RhpHardwareExceptionHandler(uintptr_t faultCode, uintptr_t faultAddress,
    PAL_LIMITED_CONTEXT* palContext, uintptr_t* arg0Reg, uintptr_t* arg1Reg);

#endif // __HARDWARE_EXCEPTIONS_H__
