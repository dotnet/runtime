// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include <unixasmmacros.inc>

#define POINTER_SIZE 0x08

#define THUNKS_MAP_SIZE 0x8000

// Data of a thunk is 2 pointers at mapSize bytes past the thunk: the context, passed to the target in $t2,
// and the target.
.macro THUNK mapSize
    pcaddi  $t7, (\mapSize >> 2)
    ld.d    $t2, $t7, 0
    ld.d    $t8, $t7, POINTER_SIZE
    jirl    $r0, $t8, 0
.endm

// ThunkBlocks_AllocateThunksMapping copies one of these to every thunk slot of a mapping. The mapping is
// THUNKS_MAP_SIZE, or the page size if it is larger.
    .text
    .p2align 4
    .global C_FUNC(RhpThunkTemplate)
C_FUNC(RhpThunkTemplate):
    THUNK THUNKS_MAP_SIZE

    .global C_FUNC(RhpThunkTemplate64K)
C_FUNC(RhpThunkTemplate64K):
    THUNK 0x10000
