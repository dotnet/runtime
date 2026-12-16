;; Licensed to the .NET Foundation under one or more agreements.
;; The .NET Foundation licenses this file to you under the MIT license.

include asmmacros.inc

THUNKS_MAP_SIZE     equ 8000h
POINTER_SIZE        equ 8

;; ThunkBlocks_AllocateThunksMapping copies this to every thunk slot of a mapping. The data of a thunk is 2
;; pointers at THUNKS_MAP_SIZE bytes past the thunk: the context, passed to the target in r10, and the target.
LEAF_ENTRY RhpThunkTemplate, _TEXT
        mov     r10, qword ptr [RhpThunkTemplate + THUNKS_MAP_SIZE]
        jmp     qword ptr [RhpThunkTemplate + THUNKS_MAP_SIZE + POINTER_SIZE]
        int     3
        int     3
        int     3
LEAF_END RhpThunkTemplate, _TEXT

        end
