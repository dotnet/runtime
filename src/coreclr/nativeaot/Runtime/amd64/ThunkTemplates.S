// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

.intel_syntax noprefix
#include <unixasmmacros.inc>

#define THUNKS_MAP_SIZE 0x8000
#define POINTER_SIZE 0x08

// ThunkBlocks_AllocateThunksMapping copies this to every thunk slot of a mapping. The data of a thunk is 2
// pointers at THUNKS_MAP_SIZE bytes past the thunk: the context, passed to the target in r10, and the target.
LEAF_ENTRY RhpThunkTemplate, _TEXT
        // RIP-relative displacements are counted from the end of each instruction
        mov     r10, qword ptr [rip + THUNKS_MAP_SIZE - 7]
        jmp     qword ptr [rip + THUNKS_MAP_SIZE + POINTER_SIZE - 13]
        int     3
        int     3
        int     3
LEAF_END RhpThunkTemplate, _TEXT
