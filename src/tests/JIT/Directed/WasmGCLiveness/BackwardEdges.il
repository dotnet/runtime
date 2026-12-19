// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

.assembly extern System.Runtime { .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A) }
.assembly BackwardEdges { }

.class public abstract sealed BackwardEdges extends [System.Runtime]System.Object
{
    .method public static void SwitchLoop(int32& started, int32& stop) cil managed noinlining
    {
        .maxstack 2
        ldarg.0
        ldc.i4.1
        volatile.
        stind.i4
    LOOP:
        ldarg.1
        volatile.
        ldind.i4
        switch (LOOP)
        ret
    }

    .method public static void LeaveLoop(int32& started, int32& stop) cil managed noinlining
    {
        .maxstack 2
        ldarg.0
        ldc.i4.1
        volatile.
        stind.i4
    LOOP:
        nop
        .try
        {
            ldarg.1
            volatile.
            ldind.i4
            brtrue.s EXIT_TRY
            leave.s LOOP
        EXIT_TRY:
            leave.s DONE
        }
        finally
        {
            endfinally
        }
    DONE:
        ret
    }
}
