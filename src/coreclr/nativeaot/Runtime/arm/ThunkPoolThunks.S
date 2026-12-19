// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

.syntax unified
.thumb

#include <unixasmmacros.inc>

// PC-relative literal loads have a 4KB range, so the mapping is one page
#define THUNKS_MAP_SIZE 0x1000

// Data of a thunk is 2 pointers at mapSize bytes past the thunk: the context, passed to the target in r12,
// and the target.
.macro THUNK mapSize
    ldr.w   r12, [pc, #(\mapSize - 4)]
    ldr.w   pc, [pc, #(\mapSize - 4)]
.endm

// ThunkBlocks_AllocateThunksMapping copies this to every thunk slot of a mapping
    .text
    .p2align 3
    .global C_FUNC(RhpThunkTemplate)
C_FUNC(RhpThunkTemplate):
    THUNK THUNKS_MAP_SIZE
