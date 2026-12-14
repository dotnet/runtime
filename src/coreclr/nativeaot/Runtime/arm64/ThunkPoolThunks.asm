;; Licensed to the .NET Foundation under one or more agreements.
;; The .NET Foundation licenses this file to you under the MIT license.

#include "AsmMacros.h"

THUNKS_MAP_SIZE     equ 0x8000

    TEXTAREA

;; ThunkBlocks_AllocateThunksMapping copies this to every thunk slot of a mapping
    LEAF_ENTRY RhpThunkTemplate
        STUB_PRECODE_THUNK RhpThunkTemplate, THUNKS_MAP_SIZE

        brk     0xf000      ;; Stubs need to be 16-byte aligned for CFG table. Filling padding with a
                            ;; deterministic brk instruction, instead of having it just filled with zeros.
    LEAF_END RhpThunkTemplate

    end
