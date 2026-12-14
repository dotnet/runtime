;; Licensed to the .NET Foundation under one or more agreements.
;; The .NET Foundation licenses this file to you under the MIT license.

include asmmacros.inc

THUNKS_MAP_SIZE     equ 8000h

;; ThunkBlocks_AllocateThunksMapping copies this to every thunk slot of a mapping
LEAF_ENTRY RhpThunkTemplate, _TEXT
        STUB_PRECODE_THUNK THUNKS_MAP_SIZE
        int     3
        int     3
        int     3
LEAF_END RhpThunkTemplate, _TEXT

        end
