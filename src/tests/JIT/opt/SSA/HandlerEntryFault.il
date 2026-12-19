// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

.assembly extern System.Runtime { .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A) }
.assembly extern xunit.core {}
.assembly HandlerEntryFault {}

.class public auto ansi HandlerEntryFault extends [System.Runtime]System.Object
{
    .field private static int32 observed

    .method private static void ThrowIf(bool condition) cil managed noinlining
    {
        .maxstack 1
        ldarg.0
        brfalse.s Done
        newobj instance void [System.Runtime]System.Exception::.ctor()
        throw
    Done:
        ret
    }

    // The fault observes the value before the reset, and must not run on the
    // normal path. C# cannot express a fault clause.
    .method private static int32 Observe(int32 input, bool fail) cil managed noinlining aggressiveoptimization
    {
        .maxstack 1
        .locals init (int32 x)
        ldc.i4.m1
        stsfld int32 HandlerEntryFault::observed
        ldarg.0
        stloc.0
        .try
        {
            .try
            {
                ldarg.1
                call void HandlerEntryFault::ThrowIf(bool)
                ldc.i4.5
                stloc.0
                leave.s Done
            }
            fault
            {
                ldloc.0
                stsfld int32 HandlerEntryFault::observed
                endfinally
            }
        }
        catch [System.Runtime]System.Exception
        {
            pop
            leave.s Done
        }
    Done:
        ldsfld int32 HandlerEntryFault::observed
        ret
    }

    .method public static int32 TestEntryPoint() cil managed
    {
        .custom instance void [xunit.core]Xunit.FactAttribute::.ctor() = (01 00 00 00)
        .entrypoint
        .maxstack 2
        ldc.i4.s 23
        ldc.i4.0
        call int32 HandlerEntryFault::Observe(int32, bool)
        ldc.i4.m1
        bne.un.s Fail
        ldc.i4.s 23
        ldc.i4.1
        call int32 HandlerEntryFault::Observe(int32, bool)
        ldc.i4.s 23
        bne.un.s Fail
        ldc.i4.s 100
        ret
    Fail:
        ldc.i4.m1
        ret
    }
}
