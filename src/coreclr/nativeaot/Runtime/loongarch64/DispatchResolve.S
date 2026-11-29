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

//
// RhpInterfaceDispatchSlow
//
// Saves the arguments in a TransitionBlock (see PROLOG_WITH_TRANSITION_BLOCK), calls RhpCidResolve with the
// location of the 'this' argument to resolve the interface dispatch cell and then jumps to the resolved target with
// the original arguments.
//
// INPUT:  a0-a7, f0-f7, stack space: arguments as normal
//         t8: interface dispatch cell
//
// NOTE: StackFrameIterator::UnwindInterfaceDispatchSlowThunk hard-codes the frame layout. The stack walker reports
// everything between the base of the TransitionBlock and the top of the stack passed arguments conservatively.
//
    NESTED_ENTRY RhpInterfaceDispatchSlow, _TEXT, NoHandler

        PROLOG_WITH_TRANSITION_BLOCK

        addi.d  $a0, $sp, __PWTB_ArgumentRegisters
        ori     $a1, $t8, 0
        bl      C_FUNC(RhpCidResolve)

    ALTERNATE_ENTRY ReturnFromInterfaceDispatchSlow

        // Move the result (the target address) to t3 so it doesn't get overridden when we restore the
        // argument registers.
        ori     $t3, $a0, 0

        EPILOG_WITH_TRANSITION_BLOCK_TAILCALL

        jirl    $r0, $t3, 0

    NESTED_END RhpInterfaceDispatchSlow, _TEXT
