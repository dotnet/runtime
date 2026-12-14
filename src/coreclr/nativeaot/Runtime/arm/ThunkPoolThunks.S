// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

.syntax unified
.thumb

#include <unixasmmacros.inc>

// PC-relative literal loads have a 4KB range, so the mapping is one page
#define THUNKS_MAP_SIZE 0x1000

// ThunkBlocks_AllocateThunksMapping copies this to every thunk slot of a mapping
    .text
    .p2align 3
    .global C_FUNC(RhpThunkTemplate)
C_FUNC(RhpThunkTemplate):
    STUB_PRECODE_THUNK THUNKS_MAP_SIZE
