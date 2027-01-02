; Licensed to the .NET Foundation under one or more agreements.
; The .NET Foundation licenses this file to you under the MIT license.

include <AsmMacros.inc>
include AsmConstants.inc

; STUB_PAGE_SIZE must match the behavior of GetStubCodePageSize() on this architecture/os
STUB_PAGE_SIZE = 16384

DATA_SLOT macro stub, field
    exitm @CatStr(stub, <Code + STUB_PAGE_SIZE + >, stub, <Data__>, field)
endm

; The stubs are padded to their CodeSize with breakpoints since each one is copied to a whole stub slot

LEAF_ENTRY StubPrecodeCode, _TEXT
        mov    r10, QWORD PTR [DATA_SLOT(StubPrecode, SecretParam)]
        jmp    QWORD PTR [DATA_SLOT(StubPrecode, Target)]
        db     11 dup (0CCh)
LEAF_END_MARKED StubPrecodeCode, _TEXT

LEAF_ENTRY FixupPrecodeCode, _TEXT
        jmp QWORD PTR [DATA_SLOT(FixupPrecode, Target)]
        mov    r10, QWORD PTR [DATA_SLOT(FixupPrecode, MethodDesc)]
        jmp    QWORD PTR [DATA_SLOT(FixupPrecode, PrecodeFixupThunk)]
        db     5 dup (0CCh)
LEAF_END_MARKED FixupPrecodeCode, _TEXT

ifdef FEATURE_TIERED_COMPILATION
LEAF_ENTRY CallCountingStubCode, _TEXT
        mov    rax,QWORD PTR [DATA_SLOT(CallCountingStub, RemainingCallCountCell)]
        dec    WORD PTR [rax]
        je     CountReachedZero
        jmp    QWORD PTR [DATA_SLOT(CallCountingStub, TargetForMethod)]
    CountReachedZero:
        jmp    QWORD PTR [DATA_SLOT(CallCountingStub, TargetForThresholdReached)]
LEAF_END_MARKED CallCountingStubCode, _TEXT
endif ; FEATURE_TIERED_COMPILATION

        end
