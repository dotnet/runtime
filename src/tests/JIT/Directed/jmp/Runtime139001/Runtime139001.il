// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

.assembly extern System.Runtime {}
.assembly Runtime139001 {}

.class private auto ansi Program extends [System.Runtime]System.Object
{
    .method private static int32 Countdown(int64, int32) cil managed
    {
        .maxstack 2
        ldarg.1
        brfalse.s Done
        ldarg.1
        ldc.i4.1
        sub
        starg.s 1
        jmp int32 Program::Forward(int64, int32)

    Done:
        ldarg.0
        conv.i4
        ret
    }

    .method private static int32 Forward(int64, int32) cil managed
    {
        .maxstack 0
        jmp int32 Program::Countdown(int64, int32)
    }

    .method private static int32 ParameterlessTarget() cil managed
    {
        .maxstack 1
        ldc.i4.s 42
        ret
    }

    .method private static int32 ParameterlessForward() cil managed
    {
        .maxstack 0
        .locals init ([0] int32 V_0)
        jmp int32 Program::ParameterlessTarget()
    }

    .method private static int32 Main() cil managed
    {
        .entrypoint
        .maxstack 2
        call int32 Program::ParameterlessForward()
        ldc.i4.s 42
        beq.s JumpSucceeded
        ldc.i4.0
        ret

    JumpSucceeded:
        ldc.i8 100
        ldc.i4 100000
        call int32 Program::Countdown(int64, int32)
        ret
    }
}
