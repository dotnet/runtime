// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include <unixasmmacros.inc>

// RhpInterfaceDispatch and RhpDispatchResolve are shared with CoreCLR, see runtime/riscv64/StubDispatch.S

// t5: interface dispatch cell, arguments passed in registers and stack space as normal
    NESTED_ENTRY RhpInterfaceDispatchSlow, _TEXT, NoHandler

        // NOTE: StackFrameIterator::UnwindInterfaceDispatchSlowThunk hard-codes the frame layout
        PROLOG_WITH_TRANSITION_BLOCK

        // a0 still contains 'this'
        mv          a1, t5
        call        C_FUNC(RhpCidResolve)

ALTERNATE_ENTRY ReturnFromInterfaceDispatchSlow

        // Move the result (the target address) to t2 so it doesn't get overridden when we restore the
        // argument registers.
        mv          t2, a0

        EPILOG_WITH_TRANSITION_BLOCK_TAILCALL

        jr          t2

    NESTED_END RhpInterfaceDispatchSlow, _TEXT
