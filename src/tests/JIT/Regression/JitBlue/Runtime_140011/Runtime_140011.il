// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Mirrors the IL shape of an F# resumable state machine: a resume-only block and a
// fallthrough block both push a value that is consumed by the same merge block.
// The loop body is reachable only through a back edge, so the interpreter imports it
// after the resume-only block and the merge block have already been emitted.

.assembly extern System.Runtime { .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A ) }
.assembly extern xunit.core { }
.assembly Runtime_140011 { }

.class Runtime_140011 extends [System.Runtime]System.Object
{
  .method public static int32 Main()
  {
    .custom instance void [xunit.core]Xunit.FactAttribute::.ctor() = (
        01 00 00 00
    )
    .entrypoint
    .locals init (int32 iter)

    // Call enough times for the interpreter to tier up to optimized code.
  LOOP:
    ldc.i4.0
    call int32 Runtime_140011::Run(bool)
    ldc.i4 0x2A3B4C5D
    ldc.i4.3
    mul
    bne.un FAIL

    ldc.i4.1
    call int32 Runtime_140011::Run(bool)
    ldc.i4 0x2A3B4C5D
    ldc.i4.3
    mul
    ldc.i4 1000
    add
    bne.un FAIL

    ldloc.0
    ldc.i4.1
    add
    dup
    stloc.0
    ldc.i4 2000
    blt LOOP

    ldc.i4 100
    ret

  FAIL:
    ldc.i4 101
    ret
  }

  .method private static int32 Run(bool resume) noinlining
  {
    .locals init (int32 i, int32 sum)

    ldarg.0
    brtrue.s RESUME
    br.s COND

  BODY:
    ldloc.0
    ldc.i4.1
    add
    stloc.0
    br.s SUSPEND

  RESUME:
    ldc.i4 1000
    br.s MERGE

  SUSPEND:
    ldc.i4 0x2A3B4C5D

  MERGE:
    ldloc.1
    add
    stloc.1

  COND:
    ldloc.0
    ldc.i4.3
    blt.s BODY

    ldloc.1
    ret
  }
}
