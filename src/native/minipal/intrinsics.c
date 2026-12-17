// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "intrinsics.h"

// External definitions of the inline functions in intrinsics.h, for C callers that the compiler doesn't inline them into.
extern uint8_t minipal_bit_scan_forward(uint32_t* index, uint32_t mask);
extern uint8_t minipal_bit_scan_forward64(uint32_t* index, uint64_t mask);
extern uint8_t minipal_bit_scan_reverse(uint32_t* index, uint32_t mask);
extern uint8_t minipal_bit_scan_reverse64(uint32_t* index, uint64_t mask);
extern uint32_t minipal_rotate_left32(uint32_t value, int shift);
extern uint32_t minipal_rotate_right32(uint32_t value, int shift);
extern void minipal_memory_barrier(void);
extern void minipal_yield_processor(void);
