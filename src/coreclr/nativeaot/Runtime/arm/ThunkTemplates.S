// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

.syntax unified
.thumb

#include <unixasmmacros.inc>

// PC-relative literal loads have a 4KB range
#define THUNKS_MAP_SIZE 0x1000

// ThunkBlocks_AllocateThunksMapping copies this to every thunk slot of a mapping. The data of a thunk is 2
// pointers at THUNKS_MAP_SIZE bytes past the thunk: the context, passed to the target in r12, and the target.
// PC reads as the instruction address + 4.
    .text
    .p2align 3
    .global C_FUNC(RhpThunkTemplate)
C_FUNC(RhpThunkTemplate):
    ldr.w   r12, [pc, #(THUNKS_MAP_SIZE - 4)]
    ldr.w   pc, [pc, #(THUNKS_MAP_SIZE - 4)]
