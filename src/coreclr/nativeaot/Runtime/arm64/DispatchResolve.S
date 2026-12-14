// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include <unixasmmacros.inc>

// RhpInterfaceDispatch and RhpDispatchResolve are shared with CoreCLR, see runtime/arm64/StubDispatch.S

// x11: interface dispatch cell, arguments passed in registers and stack space as normal
    NESTED_ENTRY RhpInterfaceDispatchSlow, _TEXT, NoHandler

        // NOTE: StackFrameIterator::UnwindInterfaceDispatchSlowThunk hard-codes the frame layout
        PROLOG_WITH_TRANSITION_BLOCK

        // x0 still contains 'this'
        mov         x1, x11
        bl          C_FUNC(RhpCidResolve)

ALTERNATE_ENTRY ReturnFromInterfaceDispatchSlow

        mov         x9, x0

        EPILOG_WITH_TRANSITION_BLOCK_TAILCALL
        EPILOG_BRANCH_REG x9

    NESTED_END RhpInterfaceDispatchSlow, _TEXT
