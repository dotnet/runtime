// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include <unixasmmacros.inc>

// RhpInterfaceDispatch and RhpDispatchResolve are shared with CoreCLR, see runtime/loongarch64/StubDispatch.S

// t8: interface dispatch cell, arguments passed in registers and stack space as normal
    NESTED_ENTRY RhpInterfaceDispatchSlow, _TEXT, NoHandler

        // NOTE: StackFrameIterator::UnwindInterfaceDispatchSlowThunk hard-codes the frame layout
        PROLOG_WITH_TRANSITION_BLOCK

        // a0 still contains 'this'
        ori     $a1, $t8, 0
        bl      C_FUNC(RhpCidResolve)

    ALTERNATE_ENTRY ReturnFromInterfaceDispatchSlow

        // Move the result (the target address) to t3 so it doesn't get overridden when we restore the
        // argument registers.
        ori     $t3, $a0, 0

        EPILOG_WITH_TRANSITION_BLOCK_TAILCALL

        jirl    $r0, $t3, 0

    NESTED_END RhpInterfaceDispatchSlow, _TEXT
