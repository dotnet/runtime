// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include <unixasmmacros.inc>

// The largest page size of the platforms that use this
#define THUNKS_MAP_SIZE 0x10000
#define POINTER_SIZE 0x08

// ThunkBlocks_AllocateThunksMapping copies this to every thunk slot of a mapping. The data of a thunk is 2
// pointers at THUNKS_MAP_SIZE bytes past the thunk: the context, passed to the target in $t2, and the target.
LEAF_ENTRY RhpThunkTemplate, _TEXT
        pcaddi  $t7, (THUNKS_MAP_SIZE >> 2)
        ld.d    $t2, $t7, 0
        ld.d    $t8, $t7, POINTER_SIZE
        jirl    $r0, $t8, 0
LEAF_END RhpThunkTemplate, _TEXT
