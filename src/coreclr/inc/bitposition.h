// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#ifndef _BITPOSITION_H_
#define _BITPOSITION_H_

#include <minipal/intrinsics.h>

//------------------------------------------------------------------------
// BitPosition: Return the position of the single bit that is set in 'value'.
//
// Return Value:
//    The position (0 is LSB) of bit that is set in 'value'
//
// Notes:
//    'value' must have exactly one bit set.
//    It performs the "TrailingZeroCount" operation using intrinsics.
//
inline
unsigned            BitPosition(unsigned value)
{
    _ASSERTE((value != 0) && ((value & (value-1)) == 0));
    uint32_t index;
    minipal_bit_scan_forward(&index, value);
    return index;
}


#ifdef HOST_64BIT
//------------------------------------------------------------------------
// BitPosition: Return the position of the single bit that is set in 'value'.
//
// Return Value:
//    The position (0 is LSB) of bit that is set in 'value'
//
// Notes:
//    'value' must have exactly one bit set.
//    It performs the "TrailingZeroCount" operation using intrinsics.
//
inline
unsigned            BitPosition(uint64_t value)
{
    _ASSERTE((value != 0) && ((value & (value-1)) == 0));
    uint32_t index;
    minipal_bit_scan_forward64(&index, value);
    return index;
}
#endif // HOST_64BIT

#endif
