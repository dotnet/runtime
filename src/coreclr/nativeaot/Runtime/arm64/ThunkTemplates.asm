;; Licensed to the .NET Foundation under one or more agreements.
;; The .NET Foundation licenses this file to you under the MIT license.

#include "AsmMacros.h"

THUNKS_MAP_SIZE     equ 0x8000
POINTER_SIZE        equ 0x08

    TEXTAREA

;; ThunkBlocks_AllocateThunksMapping copies this to every thunk slot of a mapping. The data of a thunk is 2
;; pointers at THUNKS_MAP_SIZE bytes past the thunk: the context, passed to the target in x12, and the target.
    LEAF_ENTRY RhpThunkTemplate
        ldr      x10, RhpThunkTemplate + THUNKS_MAP_SIZE + POINTER_SIZE
        ldr      x12, RhpThunkTemplate + THUNKS_MAP_SIZE
        br       x10

        brk     0xf000      ;; Stubs need to be 16-byte aligned for CFG table. Filling padding with a
                            ;; deterministic brk instruction, instead of having it just filled with zeros.
    LEAF_END RhpThunkTemplate

    end
