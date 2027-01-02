// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include <unixasmmacros.inc>

// The largest page size of the platforms that use this
#define THUNKS_MAP_SIZE 0x10000
#define POINTER_SIZE 0x08

// ThunkBlocks_AllocateThunksMapping copies this to every thunk slot of a mapping. The data of a thunk is 2
// pointers at THUNKS_MAP_SIZE bytes past the thunk: the context, passed to the target in t2, and the target.
// The assembler compresses the jr, so a c.ebreak pads the thunk to 16 bytes.
LEAF_ENTRY RhpThunkTemplate, _TEXT
        auipc   t1, (THUNKS_MAP_SIZE >> 12)
        ld      t2, 0(t1)
        ld      t1, POINTER_SIZE(t1)
        jr      t1
        c.ebreak
LEAF_END RhpThunkTemplate, _TEXT
