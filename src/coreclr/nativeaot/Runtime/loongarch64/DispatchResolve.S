// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include <unixasmmacros.inc>

// Dispatching version of RhpResolveInterfaceMethod
.macro INTERFACE_DISPATCH DispatchName, ReturnTarget, DispatchCellReg

LEAF_ENTRY \DispatchName, _TEXT

        // Load the MethodTable from the object instance in $a0.
        // Trigger an AV if we're dispatching on a null this.
        // The exception handling infrastructure is aware of the fact that this is the first
        // instruction of RhpInterfaceDispatch and uses it to translate an AV here
        // to a NullReferenceException at the callsite.
        ld.d    $t0, $a0, 0

        // DispatchCellReg currently contains the indirection cell address.
        // The cell is { cached MethodTable, cached code }; the writer stores Code
        // first and publishes the entry with a release store of MethodTable. The
        // load-acquire barrier (dbar 0x14) after the MethodTable load keeps the load
        // of Code below from being satisfied before it, like the ldar in the arm64 helper.
        ld.d    $t5, \DispatchCellReg, 0
        dbar    0x14
        bne     $t5, $t0, LOCAL_LABEL(Hashtable\@) // not the monomorphic MethodTable?

        ld.d    $t7, \DispatchCellReg, 8           // cached monomorphic resolved code address
.if \ReturnTarget
        ori     $a0, $t7, 0
        jirl    $r0, $ra, 0
.else
        jirl    $r0, $t7, 0
.endif

LOCAL_LABEL(Hashtable\@):

        // $t0 = MethodTable, DispatchCellReg = indirection cell address
        // Look up the target in the dispatch cache hashtable (GenericCache<Key, nint>).
        // Only the temporaries $t0-$t7 are used, so no argument register spilling is needed.
        //
        // Register use in the probe loop:
        //   $t0 = MethodTable, $t1 = Entry[] table, $t2 = bucket index, $t3 = current entry,
        //   $t4 = version snapshot, $t5 = scratch, $t6 = probe count i, $t7 = cached code.

        // Load the _table field (Entry[]) from the cache struct.
        PREPARE_EXTERNAL_VAR_INDIRECT g_pDispatchCache, $t1
        ld.d    $t1, $t1, 0

        // Compute 32-bit hash from Key.GetHashCode():
        // hash = IntPtr.GetHashCode(RotateLeft(dispatchCell, 16) ^ objectType)
        rotri.d $t2, \DispatchCellReg, 48       // RotateLeft(cell, 16)
        xor     $t2, $t2, $t0                   // combined = RotateLeft(cell, 16) ^ MethodTable
        srai.d  $t3, $t2, 32                    // upper32 = combined >> 32 (arithmetic)
        xor     $t2, $t2, $t3
        addi.w  $t2, $t2, 0                     // hash = (int)lower32 ^ (int)upper32, sign-extended

        // HashToBucket: bucket = (hash * 0x9E3779B97F4A7C15) >> hashShift
        li.d    $t3, -7046029254386353131       // 0x9E3779B97F4A7C15
        mul.d   $t2, $t2, $t3
        ld.bu   $t3, $t1, 0x10                  // hashShift from Element[0]._info
        srl.d   $t2, $t2, $t3                   // bucket index
        ori     $t6, $zero, 0                   // probe count i = 0

LOCAL_LABEL(ProbeLoop\@):
        // Compute entry address: Element(table, index) = table + 0x10 + (index + 1) * 0x20
        slli.d  $t3, $t2, 5
        add.d   $t3, $t3, $t1
        addi.d  $t3, $t3, 0x30

        // Read the version snapshot (seqlock protocol) with acquire semantics, so the key and
        // value loads below see the data written before this version was published.
        ld.w    $t4, $t3, 0
        dbar    0x14
        andi    $t5, $t4, 1
        bnez    $t5, LOCAL_LABEL(ProbeMiss\@)   // odd: entry being written

        // Compare key (dispatchCell, objectType)
        ld.d    $t5, $t3, 8
        bne     $t5, \DispatchCellReg, LOCAL_LABEL(ProbeMiss\@)
        ld.d    $t5, $t3, 16
        bne     $t5, $t0, LOCAL_LABEL(ProbeMiss\@)

        // Read the cached code pointer.
        ld.d    $t7, $t3, 24

        // Order the value load before the version re-read, so that a writer which
        // touched this entry in between is guaranteed to show up as a version change.
        dbar    0x14

        // Re-verify version has not changed.
        ld.w    $t5, $t3, 0
        bne     $t5, $t4, LOCAL_LABEL(CacheMiss\@)

        // Dispatch to cached target.
.if \ReturnTarget
        ori     $a0, $t7, 0
        jirl    $r0, $ra, 0
.else
        jirl    $r0, $t7, 0
.endif

LOCAL_LABEL(ProbeMiss\@):
        // If version is zero the rest of the bucket is unclaimed - stop probing.
        beqz    $t4, LOCAL_LABEL(CacheMiss\@)

        // Quadratic reprobe: i++; index = (index + i) & tableMask. Give up after
        // eight probes, matching arm64.
        addi.d  $t6, $t6, 1
        add.d   $t2, $t2, $t6
        ld.w    $t5, $t1, 8                     // table.Length
        addi.d  $t5, $t5, -2                    // TableMask = Length - 2
        and     $t2, $t2, $t5
        ori     $t5, $zero, 8
        blt     $t6, $t5, LOCAL_LABEL(ProbeLoop\@)

LOCAL_LABEL(CacheMiss\@):
.if \ReturnTarget
        b       C_FUNC(RhpCidResolve)
.else
        // DispatchCellReg ($t8) contains the indirection cell address
        b       C_FUNC(RhpInterfaceDispatchSlow)
.endif

LEAF_END \DispatchName, _TEXT

.endm

        INTERFACE_DISPATCH RhpInterfaceDispatch, 0, $t8
        INTERFACE_DISPATCH RhpDispatchResolve, 1, $a1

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
