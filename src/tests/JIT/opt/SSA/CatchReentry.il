// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

.assembly extern System.Runtime { .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A) }
.assembly extern xunit.core {}
.assembly CatchReentry {}

.class public auto ansi CatchReentry extends [System.Runtime]System.Object
{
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

    // A catch can leave to any instruction in its try. This requires IL since C#
    // cannot express the branch back to Resume.
    .method private static int32 ResumeInTry(bool throwAgain) cil managed noinlining aggressiveoptimization
    {
        .maxstack 1
        .locals init (int32 x)

        ldc.i4.0
        stloc.0
        .try
        {
            newobj instance void [System.Runtime]System.InvalidOperationException::.ctor()
            throw

        Resume:
            // If this call throws, the second catch must see x = 1 from the first catch.
            ldarg.0
            call void CatchReentry::ThrowIf(bool)
            ldc.i4.0
            stloc.0
            leave.s Done
        }
        catch [System.Runtime]System.InvalidOperationException
        {
            pop
            ldc.i4.1
            stloc.0
            leave.s Resume
        }
        catch [System.Runtime]System.Exception
        {
            pop
            leave.s Done
        }
    Done:
        ldloc.0
        ret
    }

    // Memory-SSA coverage for the same re-entry edge. Unlike the scalar case,
    // these loads remain conservative on the old JIT, so they also pass without
    // the fix. Both paths check that propagating the incoming memory state
    // preserves the value stored by the first catch or the subsequent reset.
    // Exercise an array element first, then an arbitrary byref.
    .method private static int32 ResumeHeap(int32[] buffer, bool throwAgain) cil managed noinlining aggressiveoptimization
    {
        .maxstack 3

        ldarg.0
        ldc.i4.0
        ldc.i4.0
        stelem.i4
        .try
        {
            newobj instance void [System.Runtime]System.InvalidOperationException::.ctor()
            throw

        Resume:
            // Throw before resetting memory, without a call that would kill its value number.
            ldc.i4.1
            ldc.i4.1
            ldarg.1
            sub
            div
            pop
            ldarg.0
            ldc.i4.0
            ldc.i4.0
            stelem.i4
            leave.s Done
        }
        catch [System.Runtime]System.InvalidOperationException
        {
            pop
            ldarg.0
            ldc.i4.0
            ldc.i4.1
            stelem.i4
            leave.s Resume
        }
        catch [System.Runtime]System.Exception
        {
            pop
            leave.s Done
        }
    Done:
        ldarg.0
        ldc.i4.0
        ldelem.i4
        ret
    }

    // Exercise byref-exposed memory SSA on the re-entry edge.
    .method private static int32 ResumeByref(int32& location, bool throwAgain) cil managed noinlining aggressiveoptimization
    {
        .maxstack 3

        ldarg.0
        ldc.i4.0
        stind.i4
        .try
        {
            newobj instance void [System.Runtime]System.InvalidOperationException::.ctor()
            throw

        Resume:
            // Throw before resetting memory, without a call that would kill its value number.
            ldc.i4.1
            ldc.i4.1
            ldarg.1
            sub
            div
            pop
            ldarg.0
            ldc.i4.0
            stind.i4
            leave.s Done
        }
        catch [System.Runtime]System.InvalidOperationException
        {
            pop
            ldarg.0
            ldc.i4.1
            stind.i4
            leave.s Resume
        }
        catch [System.Runtime]System.Exception
        {
            pop
            leave.s Done
        }
    Done:
        ldarg.0
        ldind.i4
        ret
    }

    .method public static int32 TestEntryPoint() cil managed
    {
        .custom instance void [xunit.core]Xunit.FactAttribute::.ctor() = (01 00 00 00)
        .entrypoint
        .maxstack 3
        .locals init (int32[] buffer)
        ldc.i4.0
        call int32 CatchReentry::ResumeInTry(bool)
        brtrue Fail
        ldc.i4.1
        call int32 CatchReentry::ResumeInTry(bool)
        ldc.i4.1
        bne.un Fail

        ldc.i4.1
        newarr [System.Runtime]System.Int32
        stloc.0
        ldloc.0
        ldc.i4.0
        call int32 CatchReentry::ResumeHeap(int32[], bool)
        brtrue Fail
        ldloc.0
        ldc.i4.1
        call int32 CatchReentry::ResumeHeap(int32[], bool)
        ldc.i4.1
        bne.un Fail
        ldloc.0
        ldc.i4.0
        ldelema [System.Runtime]System.Int32
        ldc.i4.0
        call int32 CatchReentry::ResumeByref(int32&, bool)
        brtrue Fail
        ldloc.0
        ldc.i4.0
        ldelema [System.Runtime]System.Int32
        ldc.i4.1
        call int32 CatchReentry::ResumeByref(int32&, bool)
        ldc.i4.1
        bne.un Fail
        ldc.i4.s 100
        ret
    Fail:
        ldc.i4.m1
        ret
    }
}
