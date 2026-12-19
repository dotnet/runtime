// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include <unixasmmacros.inc>

// The largest page size of the platforms that use this
#define THUNKS_MAP_SIZE 0x10000
#define POINTER_SIZE 0x08

// ThunkBlocks_AllocateThunksMapping copies this to every thunk slot of a mapping. The data of a thunk is 2
// pointers at THUNKS_MAP_SIZE bytes past the thunk: the context, passed to the target in x12, and the target.
LEAF_ENTRY RhpThunkTemplate, _TEXT
        ldr     x10, . + THUNKS_MAP_SIZE + POINTER_SIZE
        ldr     x12, . + THUNKS_MAP_SIZE - 4
        br      x10
        brk     0xf000
LEAF_END RhpThunkTemplate, _TEXT
