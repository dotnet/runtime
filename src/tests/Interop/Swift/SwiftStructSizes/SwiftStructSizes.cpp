// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include <stdint.h>
#include <platformdefines.h>

struct FourFloats
{
    float F0, F1, F2, F3;
};

// The struct is on the stack, packed, and nothing is between it and the frame pointer that the caller has saved
extern "C" DLL_EXPORT __attribute__((swiftcall)) uintptr_t getSavedFramePointerOfCaller(
    double, double, double, double, double, double, double, double, FourFloats s, int64_t x)
{
    if ((s.F0 != 1) || (s.F1 != 2) || (s.F2 != 3) || (s.F3 != 4) || (x != -1))
    {
        return 0;
    }

    uintptr_t* callerFrame = *(uintptr_t**)__builtin_frame_address(0);
    return *callerFrame;
}
