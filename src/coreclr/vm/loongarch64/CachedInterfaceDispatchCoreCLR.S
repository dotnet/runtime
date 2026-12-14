// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "asmconstants.h"
#include "unixasmmacros.inc"

#ifdef FEATURE_CACHED_INTERFACE_DISPATCH

//
// Cache miss case, call the runtime to resolve the target and update the cache.
// $t8 contains the interface dispatch cell address.
//
NESTED_ENTRY RhpInterfaceDispatchSlow, _TEXT, NoHandler

    PROLOG_WITH_TRANSITION_BLOCK

    addi.d  $a0, $sp, __PWTB_TransitionBlock    // pTransitionBlock
    ori     $a1, $t8, 0                         // indirection cell

    bl      C_FUNC(CID_ResolveWorker)
    ori     $t4, $a0, 0

    EPILOG_WITH_TRANSITION_BLOCK_TAILCALL
    EPILOG_BRANCH_REG  $t4
NESTED_END RhpInterfaceDispatchSlow, _TEXT

// $t8 contains the address of the indirection cell (which is the MethodPtrAux field of the delegate)
NESTED_ENTRY CID_VirtualOpenDelegateDispatch, _TEXT, NoHandler

    PROLOG_WITH_TRANSITION_BLOCK

    addi.d  $a0, $sp, __PWTB_TransitionBlock    // pTransitionBlock
    ori     $a1, $t8, 0                         // indirection cell

    bl      C_FUNC(CID_VirtualOpenDelegateDispatchWorker)
    ori     $t4, $a0, 0

    EPILOG_WITH_TRANSITION_BLOCK_TAILCALL
    EPILOG_BRANCH_REG  $t4
NESTED_END CID_VirtualOpenDelegateDispatch, _TEXT

#endif // FEATURE_CACHED_INTERFACE_DISPATCH
