// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "asmconstants.h"
#include "unixasmmacros.inc"

#ifdef FEATURE_CACHED_INTERFACE_DISPATCH

//
// Cache miss case, call the runtime to resolve the target and update the cache.
// t5 contains the interface dispatch cell address.
//
NESTED_ENTRY RhpInterfaceDispatchSlow, _TEXT, NoHandler

    PROLOG_WITH_TRANSITION_BLOCK

    addi  a0, sp, __PWTB_TransitionBlock    // pTransitionBlock
    addi  a1, t5, 0                         // indirection cell

    call  C_FUNC(CID_ResolveWorker)
    addi  t4, a0, 0

    EPILOG_WITH_TRANSITION_BLOCK_TAILCALL
    EPILOG_BRANCH_REG  t4
NESTED_END RhpInterfaceDispatchSlow, _TEXT

// t5 contains the address of the indirection cell (which is the MethodPtrAux field of the delegate)
NESTED_ENTRY CID_VirtualOpenDelegateDispatch, _TEXT, NoHandler

    PROLOG_WITH_TRANSITION_BLOCK

    addi  a0, sp, __PWTB_TransitionBlock    // pTransitionBlock
    addi  a1, t5, 0                         // indirection cell

    call  C_FUNC(CID_VirtualOpenDelegateDispatchWorker)
    addi  t4, a0, 0

    EPILOG_WITH_TRANSITION_BLOCK_TAILCALL
    EPILOG_BRANCH_REG  t4
NESTED_END CID_VirtualOpenDelegateDispatch, _TEXT

#endif // FEATURE_CACHED_INTERFACE_DISPATCH
