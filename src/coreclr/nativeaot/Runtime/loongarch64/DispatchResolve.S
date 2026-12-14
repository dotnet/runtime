// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include <unixasmmacros.inc>

// Dispatching version of RhpResolveInterfaceMethod
LEAF_ENTRY RhpInterfaceDispatch, _TEXT

        // Load the MethodTable from the object instance in a0.
        // Trigger an AV if we're dispatching on a null this.
        // The exception handling infrastructure is aware of the fact that this is the first
        // instruction of RhpInterfaceDispatch and uses it to translate an AV here
        // to a NullReferenceException at the callsite.
        ld.d    $zero, $a0, 0

        // $t8 contains the indirection cell address
        b       C_FUNC(RhpInterfaceDispatchSlow)

LEAF_END RhpInterfaceDispatch, _TEXT

// Resolve helper for the standard calling convention.
// $a0 = object instance, $a1 = indirection cell address, result in $a0.
LEAF_ENTRY RhpDispatchResolve, _TEXT

        // Load the MethodTable from the object instance in $a0.
        // Trigger an AV if we're dispatching on a null this.
        ld.d    $t0, $a0, 0

        b       C_FUNC(RhpResolveInterfaceMethod)

LEAF_END RhpDispatchResolve, _TEXT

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
